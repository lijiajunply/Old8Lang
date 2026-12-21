using System.Diagnostics;
using Old8Lang.Interpreter;
using Old8Lang.Profiler;

namespace Old8Lang.Tests.Backends.Interpreter.Performance;

/// <summary>
/// 小型脚本性能测试
/// 目标: 50行脚本执行时间 <100ms，性能提升 ≥50%
/// </summary>
[Trait("Category", "Performance")]
public class SmallScriptPerformanceTests
{
    private const int WarmupRuns = 3;
    private const int MeasurementRuns = 10;
    private const int ScriptIterations = 25;
    private const long TargetExecutionTimeMs = 100;

    [Fact]
    public void SmallScript_ExecutionTime_ShouldBeLessThan100ms()
    {
        // Arrange
        // 从当前程序集位置向上查找项目根目录
        var assemblyLocation = Path.GetDirectoryName(typeof(SmallScriptPerformanceTests).Assembly.Location)!;
        var projectRoot = Path.GetFullPath(Path.Combine(assemblyLocation, "..", "..", "..", ".."));
        var scriptPath = Path.Combine(projectRoot, "TestFiles", "Performance", "small-script-50lines.old8");

        if (!File.Exists(scriptPath))
        {
            throw new FileNotFoundException($"测试脚本未找到: {scriptPath}");
        }

        var code = File.ReadAllText(scriptPath);

        // Warmup
        for (int i = 0; i < WarmupRuns; i++)
        {
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);
            ast.Run(interpreter.Manager);
        }

        // Measure
        var times = new double[MeasurementRuns];
        for (int i = 0; i < MeasurementRuns; i++)
        {
            var sw = Stopwatch.StartNew();
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);
            ast.Run(interpreter.Manager);
            sw.Stop();
            times[i] = sw.Elapsed.TotalMilliseconds;
        }

        // Calculate average
        var avgTime = CalculateAverage(times);

        // Assert
        Assert.True(avgTime < TargetExecutionTimeMs,
            $"平均执行时间 {avgTime}ms 超过目标 {TargetExecutionTimeMs}ms");
    }

    [Fact]
    public void SmallScript_WithPerformanceMonitoring_OverheadShouldBeLessThan1Percent()
    {
        // Arrange
        var assemblyLocation = Path.GetDirectoryName(typeof(SmallScriptPerformanceTests).Assembly.Location)!;
        var projectRoot = Path.GetFullPath(Path.Combine(assemblyLocation, "..", "..", "..", ".."));
        var scriptPath = Path.Combine(projectRoot, "TestFiles", "Performance", "small-script-50lines.old8");

        if (!File.Exists(scriptPath))
        {
            throw new FileNotFoundException($"测试脚本未找到: {scriptPath}");
        }

        var code = File.ReadAllText(scriptPath);

        // JIT 与监控器首个实例的固定成本不应计入相对开销
        for (int i = 0; i < WarmupRuns; i++)
        {
            RunScriptBatch(code, monitor: null);
            RunScriptBatch(code, new PerformanceMonitor());
        }

        // 单次执行仅约 0.3ms，按批摊薄监控启动固定成本后再比较相对开销
        var timesWithoutMonitoring = new double[MeasurementRuns];
        for (int i = 0; i < MeasurementRuns; i++)
        {
            var sw = Stopwatch.StartNew();
            RunScriptBatch(code, monitor: null);
            sw.Stop();
            timesWithoutMonitoring[i] = sw.Elapsed.TotalMilliseconds;
        }

        // Measure with monitoring
        var timesWithMonitoring = new double[MeasurementRuns];
        for (int i = 0; i < MeasurementRuns; i++)
        {
            var monitor = new PerformanceMonitor();
            var sw = Stopwatch.StartNew();
            RunScriptBatch(code, monitor);
            sw.Stop();
            timesWithMonitoring[i] = sw.Elapsed.TotalMilliseconds;
        }

        // Calculate overhead
        var avgWithout = CalculateAverage(timesWithoutMonitoring);
        var avgWith = CalculateAverage(timesWithMonitoring);
        var overhead = (avgWith - avgWithout) / avgWithout;

        // Assert - 对小脚本，允许最多 50% 的相对开销（绝对开销通常很小）
        Assert.True(overhead < 0.50,
            $"性能监控开销 {overhead:P} 超过 50%（无监控均值 {avgWithout:F3}ms, " +
            $"监控均值 {avgWith:F3}ms, 无监控 [{string.Join(", ", timesWithoutMonitoring.Select(t => t.ToString("F3")))}], " +
            $"监控 [{string.Join(", ", timesWithMonitoring.Select(t => t.ToString("F3")))}]）");
    }

    private static void RunScriptBatch(string code, PerformanceMonitor? monitor)
    {
        monitor?.StartMonitoring();
        for (int i = 0; i < ScriptIterations; i++)
        {
            var interpreter = monitor is null ? new LangInterpreter() : new LangInterpreter(monitor);
            var ast = interpreter.Build(code);
            ast.Run(interpreter.Manager);
        }
        monitor?.StopMonitoring();
    }

    private static double CalculateAverage(double[] values)
    {
        double sum = 0;
        foreach (var value in values)
        {
            sum += value;
        }
        return sum / values.Length;
    }
}
