using System.Diagnostics;
using Old8Lang.Compiler;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Compiler.Verification;
using Old8Lang.App.Testing;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.Profiler;
using Old8Lang.Semantic;
using Old8Lang.Runtime.Options;

namespace Old8Lang.App.Commands;

/// <summary>
/// IL 模式执行文件命令
/// </summary>
public class CompilerCommand : ICommand
{
    public string Name => "-il";
    public string Description => "以 IL 模式编译并执行指定的 .old8 或 .ol 文件";
    public string Help => "使用: Old8Lang.App -il <文件名> [-D SYMBOL1] [-D SYMBOL2] ... [--env <environment>] [--il-engine roslyn] [--no-cache] [--dump-csharp] [--emit-csharp 路径] [--perf] [--perf-detailed] [--perf-output 文件] [--coverage 文件] [--disasm] [--disasm-all] [--disasm-filter 名称]\n" +
                          "别名: -c（等价，向后兼容）\n" +
                          "--env           选择项目环境（默认读取 OLD8_ENV 或 development）；\n" +
                          "--il-engine     选择 IL 后端引擎（唯一取值 roslyn，保留参数以兼容旧脚本）；\n" +
                          "--no-cache       关闭 Roslyn L1/L2 编译缓存；\n" +
                          "--dump-csharp   打印 Roslyn 后端生成的 C# 14 源码；\n" +
                          "--emit-csharp   将 Roslyn 后端生成的 C# 14 源码写入指定文件；\n" +
                          "--disasm        编译后打印入口方法的 IL 反汇编（带 .old8 源码位置穿插）；\n" +
                          "--disasm-all    编译后打印入口方法及全部用户函数的 IL 反汇编；\n" +
                          "--disasm-filter 按方法名子串筛选打印 IL 反汇编；\n" +
                          "--perf          输出编译耗时、托管内存/累计分配与函数耗时报告；--perf-output 按 .json/.csv/.md 扩展名选择格式";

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
        IlEngineKind? engineOverride = null;
        var dumpCSharp = false;
        string? emitCSharpPath = null;
        var noCache = false;
        string? disasmFilter = null;
        var scriptArgs = new List<string>();

        // 解析 -D、--env、--il-engine、--dump-csharp、--emit-csharp、--disasm-filter 参数；
        // 其余（或 -- 之后的）实参作为脚本运行期 Args 传给程序。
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
            else if (args[i] == "--il-engine" && i + 1 < args.Length)
            {
                engineOverride = args[i + 1].Trim().ToLowerInvariant() switch
                {
                    "roslyn" or "roslyncsharp" or "csharp" or "cs" => IlEngineKind.RoslynCSharp,
                    _ => null
                };
                if (engineOverride is null)
                {
                    ExecutionOutput.WriteLine($"错误: --il-engine 取值无效: {args[i + 1]}（可选: roslyn）");
                    return 1;
                }

                i++;
            }
            else if (args[i] == "--no-cache")
            {
                noCache = true;
            }
            else if (args[i] == "--dump-csharp")
            {
                dumpCSharp = true;
            }
            else if (args[i] == "--emit-csharp" && i + 1 < args.Length)
            {
                emitCSharpPath = args[i + 1];
                i++;
            }
            else if (args[i] == "--disasm-filter")
            {
                var filter = CliOptionValue.Require(args, ref i, "一个方法名");
                disasmFilter ??= filter;
            }
            else if (args[i] is "--disasm" or "--disasm-all" or "--perf" or "--perf-detailed")
            {
                // 由后续逻辑或 PerformanceCliOptions 消费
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

        // 总是创建预编译符号管理器（即使没有符号也可以处理#define等指令）
        PreprocessorSymbols preprocessorSymbols = new PreprocessorSymbols(symbols);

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

        IlCompilerOptions.FunctionProfilingEnabled = perfOptions.Requested;
        IPerformanceMonitor? monitor = perfOptions.Requested ? new PerformanceMonitor() : null;
        var reporter = new PerformanceReporter();
        var interpreter = new LangInterpreter(monitor);
        var stopwatch = new Stopwatch();
        monitor?.StartMonitoring(perfOptions.CreateConfig());
        TestRunSession? testSession = null;
        CoverageSession? coverage = null;

        try
        {
            using var projectEnvironment = ProjectEnvironmentScope.Apply(fileName, environment, printProjectInfo: false);

            // 测量解析时间
            stopwatch.Start();
            var sourceCode = Apis.FromFile(fileName);
            var semantic = TypeCheckCli.AnalyzeFile(fileName, sourceCode, SemanticTargetMode.Il,
                typeCheckOption.OverrideValue, typeInferenceEnabled: true, legacyNoTypeCheck: typeCheckOption.HasLegacyNoTypeCheck,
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
            coverage = CoverageSession.BeginCompiled("il", fileName);
            var ast = interpreter.Build(sourceCode, fileName, preprocessorSymbols);
            if (dumpCSharp || !string.IsNullOrWhiteSpace(emitCSharpPath))
            {
                var generatedSource = RoslynIlCompiler.GenerateSource(ast, fileName, interpreter);
                if (dumpCSharp)
                {
                    ExecutionOutput.WriteLine(generatedSource);
                }

                if (!string.IsNullOrWhiteSpace(emitCSharpPath))
                {
                    var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(emitCSharpPath));
                    if (!string.IsNullOrEmpty(outputDirectory))
                    {
                        Directory.CreateDirectory(outputDirectory);
                    }

                    File.WriteAllText(emitCSharpPath, generatedSource);
                }
            }

            stopwatch.Stop();
            var parseTime = stopwatch.Elapsed.TotalMilliseconds;
            var timeInfo = $"------------------\nParser Build Time : {parseTime}ms\n";
            var totalTime = parseTime;

            // 编译代码；--disasm / --disasm-all / --disasm-filter 时记录语句位置映射与全部已编译方法
            var disasmAll = args.Contains("--disasm-all");
            var disassemble = args.Contains("--disasm") || disasmAll || !string.IsNullOrEmpty(disasmFilter);
            var debugMap = disassemble ? new IlDebugMap() : null;

            stopwatch.Restart();
            var compileOptions = new CompilationOptions(Engine: engineOverride,
                UseCache: !noCache, UseDiskCache: !noCache);
            var compiledAction = Compiler.Compiler.Compile(ast, fileName, interpreter, compileOptions, debugMap);
            stopwatch.Stop();
            var compileTime = stopwatch.Elapsed.TotalMilliseconds;
            timeInfo += $"IL Compile Time : {compileTime}ms\n";
            totalTime += compileTime;

            if (disassemble && debugMap is not null)
            {
                ExecutionOutput.WriteLine("=== IL 反汇编 ===");
                if (disasmAll || !string.IsNullOrEmpty(disasmFilter))
                {
                    var methodsToPrint = new List<System.Reflection.MethodBase>();
                    if (debugMap.Method is not null)
                    {
                        methodsToPrint.Add(debugMap.Method);
                    }
                    foreach (var m in debugMap.CompiledMethods)
                    {
                        if (!methodsToPrint.Contains(m))
                        {
                            methodsToPrint.Add(m);
                        }
                    }

                    int printed = 0;
                    foreach (var m in methodsToPrint)
                    {
                        if (!string.IsNullOrEmpty(disasmFilter) &&
                            !m.Name.Contains(disasmFilter, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        ExecutionOutput.WriteLine(IlDisassembler.Disassemble(m, debugMap));
                        printed++;
                    }

                    ExecutionOutput.WriteLine($"// 共反汇编 {printed} 个方法");
                }
                else if (debugMap.Method is { } entryMethod)
                {
                    ExecutionOutput.WriteLine(IlDisassembler.Disassemble(entryMethod, debugMap));
                }
                ExecutionOutput.WriteLine("=== IL 反汇编结束 ===");
            }

            // 测量执行时间
            IlFunctionProfiler.Reset();
            IlFunctionProfiler.Enabled = perfOptions.Requested;
            stopwatch.Restart();
            using (ScriptArguments.Push(scriptArgs))
            {
                compiledAction();
            }
            stopwatch.Stop();
            var executionTime = stopwatch.Elapsed.TotalMilliseconds;
            timeInfo += $"Process Run Time : {executionTime}ms\n";
            totalTime += executionTime;
            timeInfo += $"Total : {totalTime}ms";
            ExecutionOutput.WriteLine(timeInfo);

            if (testSession?.ShouldExitNonZero == true)
            {
                return 1;
            }

            return 0;
        }
#if DEBUG
        catch (Exception e)
        {
            EditorDiagnostic.Report(e, args[0]);
            testSession?.MarkFailure(e.Message);
            throw;
        }
#else
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            EditorDiagnostic.Report(e, args[0]);
            testSession?.MarkFailure(e.Message);
            ExecutionOutput.WriteLine(e.Message);
            return 1;
        }
#endif
        finally
        {
            testSession?.Dispose();
            coverage?.Dispose();
            if (monitor is not null)
            {
                monitor.StopMonitoring();
                var metrics = monitor.GetMetrics();
                MergeIlProfilerMetrics(metrics);
                PerformanceReportWriter.Write(
                    perfOptions.Format(metrics, reporter),
                    perfOptions.OutputFile);
            }

            IlFunctionProfiler.Enabled = false;
            IlFunctionProfiler.Reset();
            IlCompilerOptions.FunctionProfilingEnabled = false;
        }
    }

    /// <summary>
    /// 把 IL 函数埋点累计值并入统一报告，使 -il --perf 也能给出函数级耗时与分配排行。
    /// </summary>
    private static void MergeIlProfilerMetrics(PerformanceMetrics metrics)
    {
        var totalCalls = 0;
        foreach (var metric in IlFunctionProfiler.GetMetrics())
        {
            var totalMs = (long)Math.Round(metric.TotalTicks * 1000.0 / Stopwatch.Frequency);
            var minMs = metric.MinTicks == long.MaxValue
                ? 0
                : (long)Math.Round(metric.MinTicks * 1000.0 / Stopwatch.Frequency);
            var maxMs = (long)Math.Round(metric.MaxTicks * 1000.0 / Stopwatch.Frequency);

            metrics.FunctionMetrics.Add(new FunctionMetrics
            {
                FunctionName = metric.FunctionName,
                CallCount = metric.CallCount,
                TotalTimeMs = totalMs,
                MinTimeMs = minMs,
                MaxTimeMs = maxMs,
                AllocatedBytes = metric.AllocatedBytes
            });
            totalCalls += metric.CallCount;
        }

        if (totalCalls > metrics.FunctionCallCount)
        {
            metrics.FunctionCallCount = totalCalls;
        }
    }
}
