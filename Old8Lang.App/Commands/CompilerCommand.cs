using System.Diagnostics;
using Old8Lang.Compiler;
using Old8Lang.Compiler.Verification;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.Profiler;

namespace Old8Lang.App.Commands;

/// <summary>
/// IL 模式执行文件命令
/// </summary>
public class CompilerCommand : ICommand
{
    public string Name => "-il";
    public string Description => "以 IL 模式编译并执行指定的 .old8 或 .ol 文件";
    public string Help => "使用: Old8Lang.App -il <文件名> [-D SYMBOL1] [-D SYMBOL2] ... [--perf] [--perf-detailed] [--perf-output 文件] [--disasm]\n" +
                          "别名: -c（等价，向后兼容）\n" +
                          "--disasm 编译后打印入口方法的 IL 反汇编（带 .old8 源码位置穿插）；\n" +
                          "--perf 输出解释器托管内存/累计分配/函数耗时报告；--perf-output 按 .json/.csv/.md 扩展名选择格式";

    public int Execute(string[] args)
    {
        if (args.Length < 1)
        {
            Console.WriteLine("错误: 缺少文件参数");
            Console.WriteLine(Help);
            return 1;
        }

        // 解析命令行参数
        var fileName = args[0];
        var symbols = new List<string>();

        // 解析 -D 参数
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "-D" && i + 1 < args.Length)
            {
                symbols.Add(args[i + 1]);
                i++; // 跳过符号名
            }
        }

        // 总是创建预编译符号管理器（即使没有符号也可以处理#define等指令）
        PreprocessorSymbols preprocessorSymbols = new PreprocessorSymbols(symbols);

        // 验证文件扩展名
        var ext = Path.GetExtension(fileName).ToLower();
        if (ext != ".old8" && ext != ".ol")
        {
            Console.WriteLine($"不支持的文件扩展名: {ext}，仅支持 .old8 和 .ol 文件");
            return 1;
        }

        var perfOptions = PerformanceCliOptions.Parse(args);
        Old8Lang.Compiler.IlCompilerOptions.FunctionProfilingEnabled = perfOptions.Requested;
        IPerformanceMonitor? monitor = perfOptions.Requested ? new PerformanceMonitor() : null;
        var reporter = new PerformanceReporter();
        var interpreter = new LangInterpreter(monitor);
        var stopwatch = new Stopwatch();
        monitor?.StartMonitoring(perfOptions.CreateConfig());

        try
        {
            // 测量解析时间
            stopwatch.Start();
            var ast = interpreter.Build(Apis.FromFile(fileName), fileName, preprocessorSymbols);
            stopwatch.Stop();
            var parseTime = stopwatch.Elapsed.TotalMilliseconds;
            var timeInfo = $"------------------\nParser Build Time : {parseTime}ms\n";
            var totalTime = parseTime;

            // 编译代码；--disasm 时同时记录语句位置映射用于反汇编穿插源码
            var disassemble = args.Contains("--disasm");
            var debugMap = disassemble ? new IlDebugMap() : null;
            var compiledAction = Compiler.Compiler.Compile(ast, fileName, interpreter, debugMap);

            if (disassemble && debugMap?.Method is { } entryMethod)
            {
                Console.WriteLine("=== IL 反汇编 ===");
                Console.WriteLine(IlDisassembler.Disassemble(entryMethod, debugMap));
                Console.WriteLine("=== IL 反汇编结束 ===");
            }

            // 测量执行时间
            IlFunctionProfiler.Reset();
            IlFunctionProfiler.Enabled = perfOptions.Requested;
            stopwatch.Restart();
            compiledAction();
            stopwatch.Stop();
            var executionTime = stopwatch.Elapsed.TotalMilliseconds;
            timeInfo += $"Process Run Time : {executionTime}ms\n";
            totalTime += executionTime;
            timeInfo += $"Total : {totalTime}ms";
            Console.WriteLine(timeInfo);

            return 0;
        }
#if DEBUG
        catch (Exception)
        {
            throw;
        }
#else
        catch (Exception e)
        {
            Console.WriteLine(e.Message);
            return 1;
        }
#endif
        finally
        {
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
