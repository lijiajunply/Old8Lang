using Old8Lang.App.Testing;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.Execution;

using Old8Lang.Profiler;
using Old8Lang.Semantic;

namespace Old8Lang.App.Commands;

/// <summary>
/// 解释执行文件命令
/// </summary>
public class FromFileCommand : ICommand
{
    public string Name => "-f";
    public string Description => "解释执行指定的 .old8 或 .ol 文件";
    public string Help => "使用: Old8Lang.App -f <文件名> [-D SYMBOL1] ... [--env <environment>] [--type-check <dynamic|checked|strict>] [--perf] [--perf-detailed] [--perf-output <file>] [--coverage <file>]";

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
        bool enablePerf = false;
        bool enablePerfDetailed = false;
        string? perfOutputFile = null;
        var scriptArgs = new List<string>();

        // 解析 -D、--env、--perf、--perf-detailed、--perf-output 参数；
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
                i++;
            }
            else if (args[i] == "--env" && i + 1 < args.Length)
            {
                environment = args[i + 1];
                i++;
            }
            else if (args[i] == "--perf")
            {
                enablePerf = true;
            }
            else if (args[i] == "--perf-detailed")
            {
                enablePerf = true;
                enablePerfDetailed = true;
            }
            else if (args[i] == "--perf-output")
            {
                perfOutputFile = CliOptionValue.Require(args, ref i, PerformanceCliOptions.OutputFileHint);
            }
            else
            {
                scriptArgs.Add(args[i]);
            }
        }

        if (SourceFileArgument.ReportIfMissing(fileName))
        {
            return 1;
        }

        if (enablePerfDetailed && CoverageSession.IsPending)
        {
            ExecutionOutput.WriteLine("错误: --coverage 不能与 --perf-detailed 同时使用");
            return 1;
        }

        using var projectEnvironment = ProjectEnvironmentScope.Apply(fileName, environment, printProjectInfo: true);

        PreprocessorSymbols preprocessorSymbols = new PreprocessorSymbols(symbols);

        // 配置性能监控
        PerformanceMonitor? monitor = null;
        if (enablePerf)
        {
            monitor = new PerformanceMonitor();
            monitor.StartMonitoring(new PerformanceMonitorConfig
            {
                Enabled = true,
                DetailedMonitoring = enablePerfDetailed,
                EnableMemoryTracking = true,
                EnableCacheTracking = true
            });
        }

        var langInterpreter = new LangInterpreter(monitor);
        TestRunSession? testSession = null;
        CoverageSession? coverage = null;

        try
        {
            var code = Apis.FromFile(fileName);
            var semantic = TypeCheckCli.AnalyzeFile(fileName, code, SemanticTargetMode.Interpreter,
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
            testSession = TestModeSession.BeginForFile(fileName, code);
            coverage = CoverageSession.Begin(langInterpreter, fileName);
            var ast = langInterpreter.Build(code, fileName, preprocessorSymbols);
            using (ScriptArguments.Push(scriptArgs))
            {
                ExecutionModeDispatcher.Execute(ast, langInterpreter.Manager);
            }

            // 输出性能报告
            if (enablePerf && monitor != null)
            {
                monitor.StopMonitoring();
                var metrics = monitor.GetMetrics();
                var reporter = new PerformanceReporter();

                if (perfOutputFile != null)
                {
                    var ext = Path.GetExtension(perfOutputFile).ToLowerInvariant();
                    string report = ext switch
                    {
                        ".json" => reporter.GenerateJsonReport(metrics),
                        ".csv" => reporter.GenerateCsvReport(metrics),
                        ".md" or ".markdown" => reporter.GenerateMarkdownReport(metrics),
                        _ => reporter.GenerateTextReport(metrics)
                    };
                    reporter.SaveReport(report, perfOutputFile);
                    ExecutionOutput.WriteLine($"性能报告已保存到: {perfOutputFile}");
                }
                else
                {
                    ExecutionOutput.WriteLine(reporter.GenerateTextReport(metrics));
                }
            }

            if (testSession?.ShouldExitNonZero == true)
            {
                return 1;
            }

            return 0;
        }
        catch (Exception e) when (e is Error.Old8Exception or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
        {
            EditorDiagnostic.Report(e, args[0]);
            monitor?.StopMonitoring();
            testSession?.MarkFailure(e.Message);
#if DEBUG
            _ = e;
            throw;
#else
            ExecutionOutput.WriteLine(e.Message);
            return 1;
#endif
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 脚本 throw 的值等其他异常由上层统一打印；这里只保证测试会话记录到脚本失败。
            monitor?.StopMonitoring();
            testSession?.MarkFailure(e.Message);
            throw;
        }
        finally
        {
            testSession?.Dispose();
            coverage?.Dispose();
        }
    }
}

