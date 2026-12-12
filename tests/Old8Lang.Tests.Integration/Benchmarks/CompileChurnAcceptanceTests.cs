using System.Text.Json;
using Old8Lang.Benchmarks.Tools;
using Xunit;

namespace Old8Lang.Tests.Integration.Benchmarks;

/// <summary>
/// CompileChurnRunner 独立验收门禁的单元测试故障注入与端到端退出码验证。
/// </summary>
public class CompileChurnAcceptanceTests
{
    private static CompileChurnRunner.CheckpointSample MakeSample(
        int iteration = 5000,
        int liveDynamicAssemblies = 0,
        int staticDelegates = 0,
        int staticFunctionValues = 0,
        int staticClosureTemplates = 0,
        int weakTracked = 5000,
        int weakAlive = 0,
        bool retainedOk = true) =>
        new(
            Iteration: iteration,
            CumulativeWorkMs: 100.0,
            AvgWorkMs: 0.02,
            TotalAllocatedBytes: 1024 * 1024,
            ManagedBytesAfterGc: 1024 * 1024,
            WorkingSetBytes: 64 * 1024 * 1024,
            PrivateMemoryBytes: 64 * 1024 * 1024,
            AssemblyLoadsDelta: iteration,
            LiveCollectibleDynamicAssemblies: liveDynamicAssemblies,
            StaticDelegatesCount: staticDelegates,
            StaticFunctionValuesCount: staticFunctionValues,
            StaticClosureTemplatesCount: staticClosureTemplates,
            WeakAssembliesTracked: weakTracked,
            WeakAssembliesAliveAfterGc: weakAlive,
            RetainedClosuresValid: retainedOk);

    private static CompileChurnRunner.ChurnReport MakeReport(
        string group = "same-lambda",
        int[]? requestedCheckpoints = null,
        int completedIterations = 5000,
        bool stoppedEarly = false,
        string? stopReason = null,
        bool finalRetainedValid = true,
        List<CompileChurnRunner.CheckpointSample>? checkpoints = null)
    {
        requestedCheckpoints ??= [100, 500, 1000, 5000];
        checkpoints ??= requestedCheckpoints
            .Select(cp => MakeSample(
                iteration: cp,
                liveDynamicAssemblies: group switch
                {
                    "retain-closures" => 5,
                    "concurrent-2" => 2,
                    "concurrent-4" => 4,
                    "control-exec" => 1,
                    _ => 0
                },
                weakTracked: group is "same-lambda" or "diff-lambda" or "reuse-host-lambda" or "retain-closures" ? cp : 0))
            .ToList();

        return new CompileChurnRunner.ChurnReport(
            Group: group,
            Label: "unit-test",
            GeneratedAtUtc: DateTime.UtcNow,
            RuntimeVersion: Environment.Version.ToString(),
            WarmupIterations: 50,
            RequestedCheckpoints: requestedCheckpoints,
            CompletedIterations: completedIterations,
            StoppedEarly: stoppedEarly,
            StopReason: stopReason,
            BaselineManagedBytesAfterGc: 512 * 1024,
            BaselineWorkingSetBytes: 60 * 1024 * 1024,
            BaselineAssemblyLoads: 10,
            FinalRetainedClosuresValid: finalRetainedValid,
            Checkpoints: checkpoints);
    }

    [Theory]
    [InlineData("same-lambda", "zero-live-expected")]
    [InlineData("diff-lambda", "zero-live-expected")]
    [InlineData("reuse-host-lambda", "zero-live-expected")]
    [InlineData("retain-closures", "retain-5-expected")]
    [InlineData("concurrent-2", "concurrent-constant-root(<=2)")]
    [InlineData("concurrent-4", "concurrent-constant-root(<=4)")]
    [InlineData("control-exec", "precompiled-baseline(<=1)")]
    [InlineData("no-lambda", "zero-live-expected")]
    public void EvaluateAcceptance_ValidBaselineGroups_PassesWithExpectedPolicy(string group, string expectedPolicy)
    {
        var report = MakeReport(group: group);
        var acceptance = CompileChurnRunner.EvaluateAcceptance(report);

        Assert.True(acceptance.Passed, string.Join("; ", acceptance.FailureReasons));
        Assert.Equal(expectedPolicy, acceptance.Policy);
        Assert.Empty(acceptance.FailureReasons);
    }

    [Fact]
    public void EvaluateAcceptance_StoppedEarly_FailsEvenWhenRetainedClosuresValid()
    {
        var report = MakeReport(
            group: "same-lambda",
            completedIterations: 500,
            stoppedEarly: true,
            stopReason: "WorkingSet growth 600.0 MiB exceeded limit",
            finalRetainedValid: true,
            checkpoints:
            [
                MakeSample(iteration: 100, weakTracked: 100),
                MakeSample(iteration: 500, weakTracked: 500)
            ]);

        var acceptance = CompileChurnRunner.EvaluateAcceptance(report);

        Assert.False(acceptance.Passed);
        Assert.Contains(acceptance.FailureReasons, r => r.Contains("stopped early", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(acceptance.FailureReasons, r => r.Contains("CompletedIterations", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(acceptance.FailureReasons, r => r.Contains("Missing requested checkpoints", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EvaluateAcceptance_MissingCheckpointWithoutEarlyStop_Fails()
    {
        var report = MakeReport(
            group: "same-lambda",
            requestedCheckpoints: [100, 500, 1000],
            completedIterations: 1000,
            checkpoints:
            [
                MakeSample(iteration: 100, weakTracked: 100),
                MakeSample(iteration: 1000, weakTracked: 1000)
            ]);

        var acceptance = CompileChurnRunner.EvaluateAcceptance(report);

        Assert.False(acceptance.Passed);
        Assert.Contains(acceptance.FailureReasons, r => r.Contains("Missing requested checkpoints: [500]", StringComparison.Ordinal));
    }

    [Fact]
    public void EvaluateAcceptance_WeakRefAliveAfterGc_Fails()
    {
        var report = MakeReport(
            group: "diff-lambda",
            requestedCheckpoints: [100, 500],
            completedIterations: 500,
            checkpoints:
            [
                MakeSample(iteration: 100, weakTracked: 100, weakAlive: 0),
                MakeSample(iteration: 500, weakTracked: 500, weakAlive: 2)
            ]);

        var acceptance = CompileChurnRunner.EvaluateAcceptance(report);

        Assert.False(acceptance.Passed);
        Assert.Contains(acceptance.FailureReasons, r => r.Contains("WeakAssembliesAliveAfterGc=2", StringComparison.Ordinal));
    }

    [Fact]
    public void EvaluateAcceptance_WeakRefTrackingMissingForLambdaGroup_Fails()
    {
        var report = MakeReport(
            group: "same-lambda",
            requestedCheckpoints: [100],
            completedIterations: 100,
            checkpoints: [MakeSample(iteration: 100, weakTracked: 0, weakAlive: 0)]);

        var acceptance = CompileChurnRunner.EvaluateAcceptance(report);

        Assert.False(acceptance.Passed);
        Assert.Contains(acceptance.FailureReasons, r => r.Contains("WeakAssembliesTracked=0", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(0, 1, 0)]
    [InlineData(0, 0, 1)]
    [InlineData(-1, 0, 0)]
    public void EvaluateAcceptance_StaticRegistryNonZeroOrProbeError_Fails(int d, int f, int t)
    {
        var report = MakeReport(
            group: "same-lambda",
            requestedCheckpoints: [100],
            completedIterations: 100,
            checkpoints:
            [
                MakeSample(
                    iteration: 100,
                    staticDelegates: d,
                    staticFunctionValues: f,
                    staticClosureTemplates: t,
                    weakTracked: 100)
            ]);

        var acceptance = CompileChurnRunner.EvaluateAcceptance(report);

        Assert.False(acceptance.Passed);
        Assert.Contains(acceptance.FailureReasons, r => r.Contains("static registry", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(4)]
    public void EvaluateAcceptance_RetainClosures_DistinguishesExpectedFiveFromUnexpectedCount(int liveAssemblies)
    {
        var report = MakeReport(
            group: "retain-closures",
            requestedCheckpoints: [100],
            completedIterations: 100,
            checkpoints: [MakeSample(iteration: 100, liveDynamicAssemblies: liveAssemblies, weakTracked: 100)]);

        var acceptance = CompileChurnRunner.EvaluateAcceptance(report);

        Assert.False(acceptance.Passed);
        Assert.Contains(acceptance.FailureReasons, r => r.Contains("outside expected range [5, 5]", StringComparison.Ordinal));
    }

    [Fact]
    public void EvaluateAcceptance_Concurrent4_DistinguishesConstantRootFromGrowth()
    {
        var report = MakeReport(
            group: "concurrent-4",
            requestedCheckpoints: [100, 500],
            completedIterations: 500,
            checkpoints:
            [
                MakeSample(iteration: 100, liveDynamicAssemblies: 4, weakTracked: 0),
                MakeSample(iteration: 500, liveDynamicAssemblies: 5, weakTracked: 0)
            ]);

        var acceptance = CompileChurnRunner.EvaluateAcceptance(report);

        Assert.False(acceptance.Passed);
        Assert.Contains(acceptance.FailureReasons, r => r.Contains("constant-root bound [0, 4]", StringComparison.Ordinal));
    }

    [Fact]
    public void EvaluateAcceptance_SameLambdaUnexpectedLiveDynamicAssembly_Fails()
    {
        var report = MakeReport(
            group: "same-lambda",
            requestedCheckpoints: [100],
            completedIterations: 100,
            checkpoints: [MakeSample(iteration: 100, liveDynamicAssemblies: 1, weakTracked: 100)]);

        var acceptance = CompileChurnRunner.EvaluateAcceptance(report);

        Assert.False(acceptance.Passed);
        Assert.Contains(acceptance.FailureReasons, r => r.Contains("outside expected range [0, 0]", StringComparison.Ordinal));
    }

    [Fact]
    public void EvaluateAcceptance_RetainedClosuresInvalid_Fails()
    {
        var report = MakeReport(
            group: "retain-closures",
            requestedCheckpoints: [100],
            completedIterations: 100,
            finalRetainedValid: false,
            checkpoints: [MakeSample(iteration: 100, liveDynamicAssemblies: 5, weakTracked: 100, retainedOk: false)]);

        var acceptance = CompileChurnRunner.EvaluateAcceptance(report);

        Assert.False(acceptance.Passed);
        Assert.Contains(acceptance.FailureReasons, r => r.Contains("FinalRetainedClosuresValid is false", StringComparison.Ordinal));
    }

    [Fact]
    public void Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8_churn_gate_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. 故障注入：--max-minutes 0 触发真实预算提前中止 -> 必须返回非零退出码
            var failExit = CompileChurnRunner.Run(
            [
                "--group", "same-lambda",
                "--label", "fault-budget",
                "--warmup", "1",
                "--checkpoints", "2,4",
                "--max-minutes", "0",
                "--out", tempDir
            ]);

            Assert.Equal(1, failExit);
            var failJsonPath = Path.Combine(tempDir, "compile_churn_fault-budget_same-lambda.json");
            Assert.True(File.Exists(failJsonPath));
            var failReport = JsonSerializer.Deserialize<CompileChurnRunner.ChurnReport>(File.ReadAllText(failJsonPath));
            Assert.NotNull(failReport);
            Assert.True(failReport!.StoppedEarly);
            Assert.NotNull(failReport.Acceptance);
            Assert.False(failReport.Acceptance!.Passed);

            // 2. 正常小规模运行：retain-closures 恰好 5 个存活动态程序集 + 弱引用 0/4 -> 返回 0
            var retainExit = CompileChurnRunner.Run(
            [
                "--group", "retain-closures",
                "--label", "pass-retain",
                "--warmup", "1",
                "--checkpoints", "2,4",
                "--out", tempDir
            ]);

            Assert.Equal(0, retainExit);
            var retainJsonPath = Path.Combine(tempDir, "compile_churn_pass-retain_retain-closures.json");
            var retainReport = JsonSerializer.Deserialize<CompileChurnRunner.ChurnReport>(File.ReadAllText(retainJsonPath));
            Assert.NotNull(retainReport);
            Assert.False(retainReport!.StoppedEarly);
            Assert.NotNull(retainReport.Acceptance);
            Assert.True(retainReport.Acceptance!.Passed, string.Join("; ", retainReport.Acceptance.FailureReasons));
            Assert.Equal(5, retainReport.Checkpoints[^1].LiveCollectibleDynamicAssemblies);
            Assert.Equal(0, retainReport.Checkpoints[^1].WeakAssembliesAliveAfterGc);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }
}
