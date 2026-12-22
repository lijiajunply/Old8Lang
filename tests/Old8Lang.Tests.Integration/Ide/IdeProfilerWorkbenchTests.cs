using System.Diagnostics;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Observability.Profiler;

namespace Old8Lang.Tests.Integration.Ide;

public sealed class IdeProfilerWorkbenchTests
{
    [Fact]
    public void CallStackAggregator_ComputesTotalAndSelfTimeAndSerializesV2Json()
    {
        var agg = new CallStackAggregator { IsEnabled = true };
        agg.Enter("<main>", "/demo/main.old8", 1);
        agg.Enter("compute", "/demo/math.old8", 12);
        Thread.SpinWait(500);
        agg.Exit();
        agg.Exit();

        var nodes = agg.BuildSnapshot();
        Assert.Equal(2, nodes.Count);
        var root = Assert.Single(nodes, n => n.ParentId == 0);
        var child = Assert.Single(nodes, n => n.ParentId == root.Id);
        Assert.Equal("<main>", root.FunctionName);
        Assert.Equal("compute", child.FunctionName);
        Assert.Equal("/demo/math.old8", child.SourceFile);
        Assert.Equal(12, child.Line);
        Assert.Equal(1, child.CallCount);
        Assert.True(root.TotalTimeMs >= child.TotalTimeMs * 0.5);

        var json = CallStackAggregator.SerializeProfileV2Json(
            "vm",
            "/demo/main.old8",
            new PhaseBreakdown(1.5, 4.2, 22.8),
            nodes,
            [new GcTimelineEvent(10.0, 0, 0.8, 4_000_000, 1_500_000)],
            [new VmOpCodeMetric("Call", 120, 0.35)],
            peakManagedHeapBytes: 8_000_000,
            totalAllocatedBytes: 12_000_000);

        var parsed = ProfilerReportParser.Parse(json);
        Assert.Equal(2, parsed.SchemaVersion);
        Assert.Equal("vm", parsed.Mode);
        Assert.NotNull(parsed.PhaseBreakdown);
        Assert.Equal(1.5, parsed.PhaseBreakdown!.ParseMs);
        Assert.NotNull(parsed.CallTree);
        Assert.Equal(2, parsed.CallTree!.Count);
        Assert.Single(parsed.GcEvents!);
        Assert.Single(parsed.VmTopOpCodes!);
        Assert.Equal(2, parsed.FunctionMetrics.Count);
    }

    [Fact]
    public void ProfilerReportParser_MaintainsV1BackwardCompatibility()
    {
        var v1Json = """
        {
          "executionTimeMs": 45.5,
          "peakManagedHeapBytes": 1048576,
          "functionMetrics": [
            { "functionName": "fib", "callCount": 100, "totalTimeMs": 40.0, "averageTimeMs": 0.4, "minTimeMs": 0.1, "maxTimeMs": 2.0, "allocatedBytes": 2048 }
          ]
        }
        """;

        var parsed = ProfilerReportParser.Parse(v1Json, "/demo/fib.old8");
        Assert.Equal(1, parsed.SchemaVersion);
        Assert.Equal(45.5, parsed.ExecutionTimeMs);
        Assert.Single(parsed.FunctionMetrics);
        Assert.Single(parsed.CallTree!);
        Assert.Equal("/demo/fib.old8", parsed.CallTree![0].SourceFile);
    }

    [Fact]
    public void ProfilerSnapshotHistory_ComputesFunctionDiffAndCrossModeComparison()
    {
        var baseReport = ProfilerReportParser.Parse("""
        {
          "schemaVersion": 2,
          "mode": "Interpreter",
          "executionTimeMs": 100.0,
          "phaseBreakdown": { "parseMs": 5.0, "compileMs": 0.0, "executeMs": 95.0 },
          "functionMetrics": [
            { "functionName": "work", "callCount": 10, "totalTimeMs": 80.0, "selfTimeMs": 80.0, "allocatedBytes": 4096 }
          ]
        }
        """);

        var fastReport = ProfilerReportParser.Parse("""
        {
          "schemaVersion": 2,
          "mode": "VM",
          "executionTimeMs": 25.0,
          "phaseBreakdown": { "parseMs": 5.0, "compileMs": 3.0, "executeMs": 17.0 },
          "functionMetrics": [
            { "functionName": "work", "callCount": 10, "totalTimeMs": 15.0, "selfTimeMs": 15.0, "allocatedBytes": 1024 }
          ]
        }
        """);

        var diff = ProfilerSnapshotHistory.ComputeDiff(baseReport, fastReport);
        var row = Assert.Single(diff);
        Assert.Equal("work", row.FunctionName);
        Assert.Equal(-65.0, row.DeltaTimeMs, precision: 2);
        Assert.True(row.IsImprovement);

        var cross = ProfilerSnapshotHistory.BuildCrossModeComparison(new Dictionary<string, ProfileReportDto>
        {
            ["Interpreter"] = baseReport,
            ["VM"] = fastReport
        });
        var vmRow = Assert.Single(cross, r => r.Mode == "VM");
        Assert.Equal(4.0, vmRow.SpeedupVsInterpreter, precision: 2);
    }

    [Fact]
    [Trait("Category", "PerformanceSmoke")]
    public void CallStackAggregator_FiveThousandFrames_CompletesWithinSmokeBudget()
    {
        var agg = new CallStackAggregator { IsEnabled = true };
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 5_000; i++)
        {
            agg.Enter($"fn_{i % 25}", "/demo/hot.old8", (i % 25) + 1);
            agg.Exit();
        }

        sw.Stop();
        var nodes = agg.BuildSnapshot();
        Assert.Equal(25, nodes.Count);
        Assert.Equal(5_000, nodes.Sum(n => n.CallCount));
        Assert.True(sw.ElapsedMilliseconds < 1500, $"5000 frames took {sw.ElapsedMilliseconds}ms");
    }
}
