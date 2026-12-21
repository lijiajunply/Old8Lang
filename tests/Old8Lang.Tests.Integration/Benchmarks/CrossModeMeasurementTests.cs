using System.Text.Json;
using Old8Lang.Benchmarks.Benchmarks.CrossMode;
using Xunit;

namespace Old8Lang.Tests.Integration.Benchmarks;

public class CrossModeMeasurementTests
{
    [Fact]
    public void ValidateJsonRecords_AllValidRecords_ReturnsTrue()
    {
        var records = Enumerable.Range(0, 1000)
            .Select(static i => JsonSerializer.Serialize(new { id = i, qty = 3, price = 100 }))
            .ToList();

        bool ok = Phase5WorkloadRunner.ValidateJsonRecords(records, expectedCount: 1000, out var error);

        Assert.True(ok);
        Assert.Null(error);
    }

    [Fact]
    public void ValidateJsonRecords_CorruptedMiddleRecord_ReturnsFalse()
    {
        var records = Enumerable.Range(0, 1000)
            .Select(static i => JsonSerializer.Serialize(new { id = i, qty = 3, price = 100 }))
            .ToList();

        // 故障注入：篡改第 500 条的 qty 字段
        records[500] = JsonSerializer.Serialize(new { id = 500, qty = 999, price = 100 });

        bool ok = Phase5WorkloadRunner.ValidateJsonRecords(records, expectedCount: 1000, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
        Assert.Contains("500", error);
    }

    [Fact]
    public void ValidateJsonRecords_MalformedJsonInMiddle_ReturnsFalse()
    {
        var records = Enumerable.Range(0, 10)
            .Select(static i => JsonSerializer.Serialize(new { id = i, qty = 3, price = 100 }))
            .ToList();

        records[4] = "{ broken json";

        bool ok = Phase5WorkloadRunner.ValidateJsonRecords(records, expectedCount: 10, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
        Assert.Contains("4", error);
    }

    [Fact]
    public void EvaluateSoakSamples_StableCurve_Passes()
    {
        var samples = new List<Phase5WorkloadRunner.SoakSample>
        {
            new(0, "Warmup", 0, 0, 0, 10.0, 2.0, 40.0, 1, 0, 0, 5.0, 0, 0, 0, 0),
            new(300, "Steady", 1000, 1000, 50, 15.0, 2.5, 50.0, 50, 5, 1, 200.0, 0, 0, 0, 0),
            new(600, "Steady", 2000, 2000, 100, 14.0, 2.6, 51.0, 100, 10, 2, 400.0, 0, 0, 0, 0),
            new(900, "Steady", 3000, 3000, 150, 16.0, 2.7, 51.0, 150, 15, 3, 600.0, 0, 0, 0, 0),
            new(1200, "Final", 4000, 4000, 200, 15.0, 2.8, 51.0, 200, 20, 4, 800.0, 0, 0, 0, 0),
        };

        var eval = Phase5WorkloadRunner.EvaluateSoakSamples(samples);

        Assert.True(eval.Passed);
        Assert.Empty(eval.FailureReasons);
    }

    [Fact]
    public void EvaluateSoakSamples_MemoryGrowthExceedsThreshold_Fails()
    {
        var samples = new List<Phase5WorkloadRunner.SoakSample>
        {
            new(0, "Warmup", 0, 0, 0, 10.0, 2.0, 40.0, 1, 0, 0, 5.0, 0, 0, 0, 0),
            new(300, "Steady", 1000, 1000, 50, 15.0, 3.0, 50.0, 50, 5, 1, 200.0, 0, 0, 0, 0),
            new(600, "Steady", 2000, 2000, 100, 20.0, 4.0, 60.0, 100, 10, 2, 400.0, 0, 0, 0, 0),
            new(900, "Steady", 3000, 3000, 150, 30.0, 11.0, 70.0, 150, 15, 3, 600.0, 0, 0, 0, 0),
            new(1200, "Final", 4000, 4000, 200, 40.0, 14.0, 80.0, 200, 20, 4, 800.0, 0, 0, 0, 0),
        };

        var eval = Phase5WorkloadRunner.EvaluateSoakSamples(samples);

        Assert.False(eval.Passed);
        Assert.Contains(eval.FailureReasons, static r => r.Contains("存活量", StringComparison.Ordinal));
    }

    [Fact]
    public void EvaluateSoakSamples_ResourceLeak_Fails()
    {
        var samples = new List<Phase5WorkloadRunner.SoakSample>
        {
            new(0, "Warmup", 0, 0, 0, 10.0, 2.0, 40.0, 1, 0, 0, 5.0, 0, 0, 0, 0),
            new(300, "Steady", 1000, 1000, 50, 15.0, 2.5, 50.0, 50, 5, 1, 200.0, 10, 10, 0, 10),
            new(600, "Final", 2000, 2000, 100, 15.0, 2.6, 51.0, 100, 10, 2, 400.0, 50, 50, 0, 50),
        };

        var eval = Phase5WorkloadRunner.EvaluateSoakSamples(samples);

        Assert.False(eval.Passed);
        Assert.Contains(eval.FailureReasons, static r => r.Contains("并发资源", StringComparison.Ordinal));
    }

    [Fact]
    public void BaselineReport_HasFailures_ReflectsUnsupportedMetrics()
    {
        var env = new CrossModeBaselineRunner.EnvironmentMetadata(
            DateTime.UtcNow, "abc", "(clean)", "Release", "macOS", "Arm64", "Arm64", 10, ".NET 10", "10.0", "cmd");
        var okMetric = new CrossModeBaselineRunner.MetricSummary(
            "VM", "HotExecute", true, null, 1, 1.0, 1.0, 0, 0, 0, 0, 0, 1000, 0, 0, 0, 0, []);
        var failMetric = new CrossModeBaselineRunner.MetricSummary(
            "IL", "HotExecute", false, "boom", 0, 0, 0, 0, 0, 0, 0, 0, null, null, 0, 0, 0, []);

        var reportWithFailure = new CrossModeBaselineRunner.BaselineReport(
            "test", env, 1, 1, "ci",
            [new CrossModeBaselineRunner.ScenarioReport("S1", "Loop", 10, "ops", 10, [okMetric], [failMetric])]);
        var reportAllOk = new CrossModeBaselineRunner.BaselineReport(
            "test", env, 1, 1, "ci",
            [new CrossModeBaselineRunner.ScenarioReport("S1", "Loop", 10, "ops", 10, [okMetric], [okMetric])]);

        Assert.True(reportWithFailure.HasFailures);
        Assert.Equal(1, reportWithFailure.FailedMetricCount);
        Assert.False(reportAllOk.HasFailures);
        Assert.Equal(0, reportAllOk.FailedMetricCount);
    }
}
