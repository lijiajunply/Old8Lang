using System.Diagnostics;
using Old8Lang.Interpreter;
using Old8Lang.Profiler;

namespace Old8Lang.Tests.Backends.Interpreter.Performance;

/// <summary>
/// 循环执行性能测试
/// 目标: 嵌套循环性能提升 ≥30%
/// </summary>
[Trait("Category", "Performance")]
public class LoopExecutionPerformanceTests
{
    private const int WarmupRuns = 3;
    private const int MeasurementRuns = 10;

    [Fact]
    public void SimpleLoop_ExecutionTime_ShouldBeFast()
    {
        // Arrange
        var code = @"
            sum <- 0
            for i <- 0, i < 10000, i <- i + 1 {
                sum <- sum + i
            }
        ";

        // Warmup
        for (int i = 0; i < WarmupRuns; i++)
        {
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);
            ast.Run(interpreter.Manager);
        }

        // Measure
        var times = new long[MeasurementRuns];
        for (int i = 0; i < MeasurementRuns; i++)
        {
            var sw = Stopwatch.StartNew();
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);
            ast.Run(interpreter.Manager);
            sw.Stop();
            times[i] = sw.ElapsedMilliseconds;
        }

        var avgTime = CalculateAverage(times);

        // Assert
        Assert.Equal(true, avgTime < 100);
    }

    [Fact]
    public void NestedLoop_ExecutionTime_ShouldBeOptimized()
    {
        // Arrange
        var code = @"
            sum <- 0
            for i <- 0, i < 100, i <- i + 1 {
                for j <- 0, j < 100, j <- j + 1 {
                    sum <- sum + i * j
                }
            }
        ";

        // Warmup
        for (int i = 0; i < WarmupRuns; i++)
        {
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);
            ast.Run(interpreter.Manager);
        }

        // Measure
        var times = new long[MeasurementRuns];
        for (int i = 0; i < MeasurementRuns; i++)
        {
            var sw = Stopwatch.StartNew();
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);
            ast.Run(interpreter.Manager);
            sw.Stop();
            times[i] = sw.ElapsedMilliseconds;
        }

        var avgTime = CalculateAverage(times);

        // Assert - 嵌套循环应该在合理时间内完成
        Assert.Equal(true, avgTime < 500);
    }

    [Fact]
    public void LoopWithInvariantHoisting_ShouldBeOptimized()
    {
        // Arrange
        var code = @"
            constant <- 100
            sum <- 0

            for i <- 0, i < 1000, i <- i + 1 {
                // 这个计算是循环不变的，应该被提升
                multiplier <- constant * 2
                sum <- sum + i * multiplier
            }
        ";

        var monitor = new PerformanceMonitor();
        monitor.StartMonitoring(new PerformanceMonitorConfig
        {
            Enabled = true,
            DetailedMonitoring = true
        });

        // Act
        var interpreter = new LangInterpreter(monitor);
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        monitor.StopMonitoring();
        var metrics = monitor.GetMetrics();

        // Assert - 循环迭代计数应该正确
        Assert.Equal(true, metrics.LoopIterationCount >= 1000);
    }

    [Fact]
    public void LoopWithVariableLookup_CacheHitRate_ShouldBeHigh()
    {
        // Arrange
        var code = @"
            global_var <- 100
            sum <- 0

            for i <- 0, i < 1000, i <- i + 1 {
                sum <- sum + global_var
            }
        ";

        var monitor = new PerformanceMonitor();
        monitor.StartMonitoring(new PerformanceMonitorConfig
        {
            Enabled = true,
            EnableCacheTracking = true
        });

        // Act
        var interpreter = new LangInterpreter(monitor);
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        monitor.StopMonitoring();
        var metrics = monitor.GetMetrics();

        // Assert - 循环内的变量查找应该有很高的缓存命中率
        Assert.Equal(true, metrics.CacheHitRate > 0.90);
    }

    private static double CalculateAverage(long[] values)
    {
        long sum = 0;
        foreach (var value in values)
        {
            sum += value;
        }
        return sum / (double)values.Length;
    }
}
