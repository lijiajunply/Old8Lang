using Old8Lang.Profiler;

namespace Old8Lang.Tests.Runtime.Diagnostics;

/// <summary>
/// M1 观测层演进测试：Markdown 报告、内存字段与 ProfilerManager 生命周期。
/// </summary>
public class PerformanceEvolutionTests
{
    [Fact]
    public void GenerateMarkdownReport_ShouldContainSessionAndFunctionRows()
    {
        using var manager = new ProfilerManager();
        manager.StartProfiling("markdown-session", "sample.old8", "VM");
        manager.RecordFunctionStart("work");
        manager.RecordFunctionEnd("work");

        var report = manager.GenerateReport(ReportFormat.Markdown);

        Assert.Contains("Old8Lang 性能分析报告", report);
        Assert.Contains("work", report);
        Assert.Contains("|", report);

        var reporter = new PerformanceReporter();
        var reporterReport = reporter.GenerateMarkdownReport(new PerformanceMetrics
        {
            ExecutionTimeMs = 12,
            MemoryUsageBytes = 2048,
            TotalAllocatedBytes = 4096,
            PeakManagedHeapBytes = 8192
        });
        Assert.Contains("托管堆", reporterReport);
        Assert.Contains("累计分配", reporterReport);

        manager.StopProfiling();
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void DetailedMonitoring_ShouldTrackFunctionAllocationAndMemoryHistory()
    {
        var monitor = new PerformanceMonitor();
        try
        {
            monitor.StartMonitoring(new PerformanceMonitorConfig
            {
                Enabled = true,
                DetailedMonitoring = true,
                EnableMemoryTracking = true,
                EnableCacheTracking = true
            });

            Assert.True(monitor.DetailedMonitoringEnabled);
            // 受控分配落在监控窗口内，确保累计分配差值有可验证的来源。
            GC.KeepAlive(new byte[4096]);
            monitor.RecordFunctionCall("hot", 3, 2048);
            monitor.RecordFunctionCall("hot", 5, 1024);
            monitor.RecordLoopIteration();

            Assert.Throws<InvalidOperationException>(() => monitor.GetMetrics());

            monitor.StopMonitoring();
            Assert.False(monitor.DetailedMonitoringEnabled);

            var metrics = monitor.GetMetrics();
            var hot = Assert.Single(metrics.FunctionMetrics);
            Assert.Equal("hot", hot.FunctionName);
            Assert.Equal(2, hot.CallCount);
            Assert.Equal(8, hot.TotalTimeMs);
            Assert.Equal(3072, hot.AllocatedBytes);
            Assert.NotEmpty(metrics.MemoryHistory);
            Assert.True(metrics.TotalAllocatedBytes > 0);
        }
        finally
        {
            if (monitor.IsMonitoring)
            {
                monitor.StopMonitoring();
            }
        }
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void DetailedMonitoring_TotalAllocatedBytes_IsPositiveAcrossRepeatedSessions()
    {
        for (var i = 0; i < 200; i++)
        {
            var monitor = new PerformanceMonitor();
            monitor.StartMonitoring(new PerformanceMonitorConfig
            {
                Enabled = true,
                DetailedMonitoring = true,
                EnableMemoryTracking = true,
                EnableCacheTracking = true
            });

            // 每个窗口内做一次受控分配，避免依赖其他测试或运行时背景分配。
            GC.KeepAlive(new byte[64]);
            monitor.RecordFunctionCall("hot", 1, 1024);
            monitor.StopMonitoring();

            var metrics = monitor.GetMetrics();
            Assert.True(metrics.TotalAllocatedBytes > 0, $"iteration {i}: TotalAllocatedBytes={metrics.TotalAllocatedBytes}");
        }
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void RecordMemoryUsage_ShouldPopulateHeapAllocationAndUnmanagedEstimate()
    {
        using var manager = new ProfilerManager();
        manager.StartProfiling("memory-session", "memory.old8", "VM");
        manager.CurrentSession!.RecordMemoryUsage();

        var snapshot = manager.CurrentSession.MemoryHistory.Last();

        Assert.True(snapshot.ManagedMemoryBytes > 0);
        // GC 报告的已提交堆在空堆/容器环境下可以合法为 0，只验证字段已被填充。
        Assert.True(snapshot.HeapSizeBytes >= 0);
        Assert.True(snapshot.TotalAllocatedBytes > 0);
        Assert.True(snapshot.UnmanagedMemoryBytes >= 0);
        Assert.True(snapshot.GcPauseTimePercentage >= 0);
        Assert.True(snapshot.TotalGcCollections >= 0);

        manager.StopProfiling();
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void StopProfiling_ShouldReturnMetricsWithAllocationTotals()
    {
        using var manager = new ProfilerManager();
        var samplingThreadId = Environment.CurrentManagedThreadId;
        manager.StartProfiling("metrics-session", "metrics.old8", "VM");
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        GC.KeepAlive(new byte[4096]);
        var allocatedAfter = GC.GetTotalAllocatedBytes(precise: true);
        Assert.True(allocatedAfter > allocatedBefore,
            $"受控分配未落在统计窗口: before={allocatedBefore}, after={allocatedAfter}, thread={samplingThreadId}");
        manager.RecordFunctionStart("noop");
        manager.RecordFunctionEnd("noop");

        var summary = manager.StopProfiling();

        Assert.NotNull(summary.Session);
        Assert.False(summary.Session.IsActive);
        Assert.True(summary.OverallScore >= 0);
        Assert.NotEmpty(summary.Session.MemoryHistory);
        var finalSnapshot = summary.Session.MemoryHistory.Last();
        Assert.True(finalSnapshot.TotalAllocatedBytes > 0,
            $"最终内存采样缺失累计分配（线程 {samplingThreadId}，快照数 {summary.Session.MemoryHistory.Count}）");
        Assert.True(finalSnapshot.TotalAllocatedBytes >= allocatedAfter,
            $"最终采样计数 {finalSnapshot.TotalAllocatedBytes} 小于结束前计数 {allocatedAfter}");
    }

    [Fact]
    public void Dispose_ShouldStopActiveProfilingWithoutThrowing()
    {
        var manager = new ProfilerManager();
        manager.StartProfiling("dispose-session", "dispose.old8", "VM");

        manager.Dispose();

        Assert.False(manager.IsProfiling);
    }
}
