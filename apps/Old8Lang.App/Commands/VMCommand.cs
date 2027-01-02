using System.Diagnostics;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.VM;
using Old8Lang.App.Testing;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Profiler;
using Old8Lang.Runtime.Dsl;
using Old8Lang.TypeSystem;
using Old8Lang.Semantic;

namespace Old8Lang.App.Commands;

/// <summary>
/// 虚拟机模式执行命令
/// </summary>
public class VMCommand : ICommand
{
    public string Name => "-vm";
    public string Description => "使用虚拟机模式编译并执行指定的 .old8 或 .ol 文件";
    public string Help => "使用: Old8Lang.App -vm <文件名> [-D SYMBOL1] [-D SYMBOL2] ... [--env <environment>] [--debug] [--disasm] [--profile] [--perf] [--perf-detailed] [--perf-output 文件] [--coverage 文件] [--debug-session] [--break 行号] [--type-check <dynamic|checked|strict>] [--no-type-check] [--no-type-inference] [--type-inference-debug]\n" +
                          "--env           选择项目环境（默认读取 OLD8_ENV 或 development）；";

    public int Execute(string[] args)
    {
        if (args.Length < 1)
        {
            ExecutionOutput.WriteLine("错误: 缺少文件参数");
            ExecutionOutput.WriteLine(Help);
            return 1;
        }

        var typeCheckOption = TypeCheckCli.Parse(args);
        if (typeCheckOption.MissingValue)
        {
            ExecutionOutput.WriteLine("错误: --type-check 缺少取值");
            return 1;
        }
        args = typeCheckOption.RemainingArgs;
        if (typeCheckOption.MissingTargetValue)
        {
            ExecutionOutput.WriteLine("错误: --target 缺少取值，可选值: f / il / vm");
            return 1;
        }
        if (typeCheckOption.InvalidTargetValue)
        {
            ExecutionOutput.WriteLine("错误: --target 取值无效，可选值: f / il / vm");
            return 1;
        }
        if (args.Length < 1)
        {
            ExecutionOutput.WriteLine("错误: 缺少文件参数");
            ExecutionOutput.WriteLine(Help);
            return 1;
        }

        // 解析命令行参数
        var fileName = args[0];
        var symbols = new List<string>();
        string? environment = null;
        var debugMode = false;
        var enableTypeChecking = true; // 默认启用类型检查
        var enableTypeInference = true; // 默认启用类型推断
        var typeInferenceDebug = false; // 默认关闭类型推断调试输出
        var disassemble = false;       // --disasm：执行前打印字节码反汇编
        var profile = false;           // --profile：执行后打印性能报告
        var debugSession = false;      // --debug-session：交互式断点/单步
        var breakLines = new List<int>(); // --break <行号>（可重复）
        var scriptArgs = new List<string>();

        // 解析参数；其余（或 -- 之后的）实参作为脚本运行期 Args 传给程序。
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--")
            {
                for (var j = i + 1; j < args.Length; j++) scriptArgs.Add(args[j]);
                break;
            }
            if (args[i] == "-D" && i + 1 < args.Length)
            {
                symbols.Add(args[i + 1]);
                i++; // 跳过符号名
            }
            else if (args[i] == "--env" && i + 1 < args.Length)
            {
                environment = args[i + 1];
                i++;
            }
            else if (args[i] == "--debug")
            {
                debugMode = true;
            }
            else if (args[i] is "--disasm" or "--dump-bytecode")
            {
                disassemble = true;
            }
            else if (args[i] == "--profile")
            {
                profile = true;
            }
            else if (args[i] is "--debug-session" or "--debugger")
            {
                debugSession = true;
            }
            else if (args[i] == "--break")
            {
                var value = CliOptionValue.Require(args, ref i, "一个行号");
                if (!int.TryParse(value, out var breakLine) || breakLine < 1)
                {
                    throw CliOptionValue.Invalid("--break", value, "从 1 开始的行号");
                }

                breakLines.Add(breakLine);
            }
            else if (args[i] == "--no-type-check")
            {
                enableTypeChecking = false;
            }
            else if (args[i] == "--no-type-inference")
            {
                enableTypeInference = false;
            }
            else if (args[i] == "--type-inference-debug")
            {
                typeInferenceDebug = true;
            }
            else if (args[i] is "--perf" or "--perf-detailed")
            {
                // 由 PerformanceCliOptions 消费
            }
            else if (args[i] == "--perf-output" && i + 1 < args.Length)
            {
                i++;
            }
            else
            {
                scriptArgs.Add(args[i]);
            }
        }

        var perfOptions = PerformanceCliOptions.Parse(args);

        // --perf 与 --profile 共用 VMProfiler：前者额外输出运行时内存段，并支持落盘。
        profile = profile || perfOptions.Requested;

        // 设置类型推断调试输出
        TypeInferenceConfig.Instance.DebugOutput = typeInferenceDebug;

        // 创建预编译符号管理器
        var preprocessorSymbols = new PreprocessorSymbols(symbols);

        // 验证文件扩展名
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is not ".old8" and not ".ol")
        {
            ExecutionOutput.WriteLine($"不支持的文件扩展名: {ext}，仅支持 .old8 和 .ol 文件");
            return 1;
        }

        if (SourceFileArgument.ReportIfMissing(fileName))
        {
            return 1;
        }

        var interpreter = new LangInterpreter();
        var stopwatch = new Stopwatch();
        TestRunSession? testSession = null;
        CoverageSession? coverage = null;

        try
        {
            using var projectEnvironment = ProjectEnvironmentScope.Apply(fileName, environment, printProjectInfo: false);

            // 测量解析时间
            stopwatch.Start();
            var sourceCode = Apis.FromFile(fileName);
            var semantic = TypeCheckCli.AnalyzeFile(fileName, sourceCode, SemanticTargetMode.Vm,
                typeCheckOption.OverrideValue, typeInferenceEnabled: enableTypeInference, legacyNoTypeCheck: typeCheckOption.HasLegacyNoTypeCheck,
                preprocessorSymbols: preprocessorSymbols);
            if (TypeCheckCli.ShouldReportDiagnostics(semantic, typeCheckOption.HasExplicitOverride))
            {
                TypeCheckCli.WriteDiagnostics(semantic, ExecutionOutput.Out, fileName);
            }
            if (TypeCheckCli.ShouldBlockBeforeExecution(semantic))
            {
                return 1;
            }
            testSession = TestModeSession.BeginForFile(fileName, sourceCode);
            coverage = CoverageSession.BeginCompiled("vm", fileName);
            var ast = interpreter.Build(sourceCode, fileName, preprocessorSymbols);
            stopwatch.Stop();
            var parseTime = stopwatch.Elapsed.TotalMilliseconds;

            // 编译为字节码
            stopwatch.Restart();
            BytecodeFile bytecodeFile;
            try
            {
                var compiler = new BytecodeCompiler
                {
                    Interpreter = interpreter,
                    EnableTypeChecking = enableTypeChecking,
                    EnableTypeInference = enableTypeInference
                };
                bytecodeFile = compiler.Compile(ast);
            }
            catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                EditorDiagnostic.Report(e, fileName);
#if DEBUG
                Console.ForegroundColor = ConsoleColor.Red;
                ExecutionOutput.WriteLine($"字节码编译失败: {e.Message}");
                ExecutionOutput.WriteLine($"错误类型: {e.GetType().Name}");
                ExecutionOutput.WriteLine($"堆栈跟踪: {e.StackTrace}");
                Console.ResetColor();
#else
                Console.ForegroundColor = ConsoleColor.Red;
                ExecutionOutput.WriteLine($"字节码编译失败: {e.Message}");
                Console.ResetColor();
#endif
                return 1;
            }
            stopwatch.Stop();
            var compileTime = stopwatch.Elapsed.TotalMilliseconds;

            // 调试输出：显示编译后的类信息
            if (debugMode)
            {
                ExecutionOutput.WriteLine("\n=== 编译后的类信息 ===");
                foreach (var classMetadata in bytecodeFile.Classes)
                {
                    ExecutionOutput.WriteLine($"类: {classMetadata.Name}");
                    ExecutionOutput.WriteLine($"  方法数量: {classMetadata.Methods.Count}");
                    foreach (var method in classMetadata.Methods)
                    {
                        ExecutionOutput.WriteLine($"    - {method.Name} (静态: {method.IsStatic})");
                    }
                }
                ExecutionOutput.WriteLine("======================\n");
            }

            // 执行字节码
            stopwatch.Restart();
            var scriptDirectory = Path.GetDirectoryName(Path.GetFullPath(fileName));
            var vm = new VirtualMachine(
                bytecodeFile,
                scriptDirectory,
                StandardLibraryRegistry.DefaultCatalog,
                DslPluginRegistry.DefaultDirectory);

            if (disassemble)
            {
                ExecutionOutput.WriteLine("\n=== 字节码反汇编 ===");
                var disassembler = new Old8Lang.Bytecode.Debugger.Disassembler(
                    bytecodeFile.ConstantPool, bytecodeFile.DebugInfo, showOffsets: true, showDebugInfo: true);
                ExecutionOutput.Write(disassembler.DisassembleProgram(bytecodeFile.Functions));
                ExecutionOutput.WriteLine("====================\n");
            }

            if (profile)
            {
                vm.Profiler = new Old8Lang.Bytecode.Profiler.VMProfiler();
            }

            if (debugSession)
            {
                var debugger = new Old8Lang.Bytecode.Debugger.VMDebugger(bytecodeFile.DebugInfo);
                debugger.Start();
                vm.Debugger = debugger;
                vm.DebugPaused = VmDebugSession.CreateHandler(debugger);

                foreach (var breakLine in breakLines)
                {
                    if (vm.AddBreakpointsAtLine(breakLine).Count == 0)
                    {
                        ExecutionOutput.WriteLine($"[调试] 行 {breakLine} 没有对应的指令，断点未生效");
                    }
                }
            }
            else if (breakLines.Count > 0)
            {
                ExecutionOutput.WriteLine("提示: --break 需要同时传入 --debug-session 才会生效");
            }

            PerformanceMonitor? metricsMonitor = null;
            if (perfOptions.Requested)
            {
                metricsMonitor = new PerformanceMonitor();
                metricsMonitor.StartMonitoring(perfOptions.CreateConfig());
            }

            try
            {
                using (ScriptArguments.Push(scriptArgs))
                {
                    vm.Execute();
                }
            }
            catch (VmDebugSession.AbortException)
            {
                ExecutionOutput.WriteLine("[调试] 已退出调试会话");
                return 0;
            }
            finally
            {
                metricsMonitor?.StopMonitoring();
            }

            stopwatch.Stop();
            var executionTime = stopwatch.Elapsed.TotalMilliseconds;

            var metrics = metricsMonitor?.GetMetrics();
            if (metrics is not null && vm.Profiler is not null)
            {
                MergeVmProfilerMetrics(vm.Profiler, metrics);
            }

            if (vm.Profiler is not null)
            {
                if (!string.IsNullOrWhiteSpace(perfOptions.OutputFile) && metrics is not null)
                {
                    var formatted = perfOptions.Format(metrics, new PerformanceReporter());
                    PerformanceReportWriter.Write(formatted, perfOptions.OutputFile);
                }
                else
                {
                    var report = vm.Profiler.GenerateReport();
                    if (perfOptions.Requested)
                    {
                        report += "\n" + PerformanceReportWriter.BuildRuntimeMemorySection();
                    }

                    ExecutionOutput.WriteLine("\n=== 性能分析报告 ===");
                    ExecutionOutput.WriteLine(report);
                    ExecutionOutput.WriteLine("====================");
                }
            }

            // 输出时间统计
            ExecutionOutput.WriteLine("------------------");
            ExecutionOutput.WriteLine($"Parser Build Time : {parseTime}ms");
            ExecutionOutput.WriteLine($"Bytecode Compile Time : {compileTime}ms");
            ExecutionOutput.WriteLine($"VM Execution Time : {executionTime}ms");
            ExecutionOutput.WriteLine($"Total : {parseTime + compileTime + executionTime}ms");

            if (testSession?.ShouldExitNonZero == true)
            {
                return 1;
            }

            return 0;
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            EditorDiagnostic.Report(e, args[0]);
            testSession?.MarkFailure(e.Message);
#if DEBUG
            Console.ForegroundColor = ConsoleColor.Red;
            ExecutionOutput.WriteLine($"虚拟机执行错误: {e.Message}");
            ExecutionOutput.WriteLine($"错误类型: {e.GetType().Name}");
            ExecutionOutput.WriteLine($"堆栈跟踪: {e.StackTrace}");
            Console.ResetColor();
#else
            Console.ForegroundColor = ConsoleColor.Red;
            ExecutionOutput.WriteLine($"虚拟机执行错误: {e.Message}");
            Console.ResetColor();
#endif
            return 1;
        }
        finally
        {
            testSession?.Dispose();
            coverage?.Dispose();
        }
    }

    /// <summary>
    /// 把 Python 无关：把 VMProfiler 的函数采样并入统一性能指标，使 --perf-output 的
    /// JSON/Markdown/CSV 与 -f/-il 同格式，并带上函数级耗时与分配。
    /// </summary>
    private static void MergeVmProfilerMetrics(Old8Lang.Bytecode.Profiler.VMProfiler profiler, PerformanceMetrics metrics)
    {
        var totalCalls = 0L;
        foreach (var profile in profiler.GetFunctionProfiles())
        {
            totalCalls += profile.CallCount;
            metrics.FunctionMetrics.Add(new FunctionMetrics
            {
                FunctionName = profile.Name,
                CallCount = (int)Math.Min(int.MaxValue, profile.CallCount),
                TotalTimeMs = (long)profile.TotalTime,
                MinTimeMs = profile.MinTime == double.MaxValue ? 0 : (long)profile.MinTime,
                MaxTimeMs = (long)profile.MaxTime,
                AllocatedBytes = profile.AllocatedBytes
            });
        }

        metrics.FunctionCallCount = (int)Math.Max(metrics.FunctionCallCount, totalCalls);
    }
}
