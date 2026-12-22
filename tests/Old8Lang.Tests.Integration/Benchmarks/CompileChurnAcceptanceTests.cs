using System.Diagnostics;
using System.Text.Json;
using Old8Lang.Benchmarks.Tools;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.Benchmarks;

/// <summary>
/// CompileChurnRunner 独立验收门禁的单元测试故障注入与端到端退出码验证。
/// </summary>
[Trait("Category", "PerformanceSmoke")]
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
        checkpoints ??= [.. requestedCheckpoints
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
                weakTracked: group is "same-lambda" or "diff-lambda" or "reuse-host-lambda" or "retain-closures" ? cp : 0))];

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
    public async Task Run_EndToEnd_BudgetStopReturnsNonZeroAndNormalRunReturnsZero()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8_churn_gate_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // 独立进程执行，避免宿主测试进程里其它用例加载/保留的动态程序集与 GC 根干扰可收集程序集计数。
            // 1. 故障注入：--max-minutes 0 触发真实预算提前中止 -> 必须返回非零退出码
            var fail = await RunCompileChurnAsync(
            [
                "--group", "same-lambda",
                "--label", "fault-budget",
                "--warmup", "1",
                "--checkpoints", "2,4",
                "--max-minutes", "0",
                "--out", tempDir
            ]);

            Assert.True(fail.ExitCode == 1,
                $"预算中止应返回 1，实际 {fail.ExitCode}。\nSTDOUT:\n{fail.Stdout}\nSTDERR:\n{fail.Stderr}");
            var failJsonPath = Path.Combine(tempDir, "compile_churn_fault-budget_same-lambda.json");
            Assert.True(File.Exists(failJsonPath), $"缺少故障注入报告: {fail.Stdout}\n{fail.Stderr}");
            var failReport = JsonSerializer.Deserialize<CompileChurnRunner.ChurnReport>(File.ReadAllText(failJsonPath));
            Assert.NotNull(failReport);
            Assert.True(failReport.StoppedEarly,
                $"预算中止报告未标记 StoppedEarly（stopReason={failReport.StopReason}）");
            Assert.NotNull(failReport.Acceptance);
            Assert.False(failReport.Acceptance!.Passed);

            // 2. 正常小规模运行：retain-closures 恰好 5 个存活动态程序集 + 弱引用 0/4 -> 返回 0
            var retain = await RunCompileChurnAsync(
            [
                "--group", "retain-closures",
                "--label", "pass-retain",
                "--warmup", "1",
                "--checkpoints", "2,4",
                "--out", tempDir
            ]);

            var retainJsonPath = Path.Combine(tempDir, "compile_churn_pass-retain_retain-closures.json");
            CompileChurnRunner.ChurnReport? retainReport = null;
            if (File.Exists(retainJsonPath))
            {
                retainReport = JsonSerializer.Deserialize<CompileChurnRunner.ChurnReport>(File.ReadAllText(retainJsonPath));
            }

            Assert.True(retain.ExitCode == 0,
                $"retain-closures 正常进程退出码={retain.ExitCode}, stoppedEarly={retainReport?.StoppedEarly}, " +
                $"stopReason={retainReport?.StopReason ?? "none"}, " +
                $"liveCollectible={retainReport?.Checkpoints.LastOrDefault()?.LiveCollectibleDynamicAssemblies}, " +
                $"weakAlive={retainReport?.Checkpoints.LastOrDefault()?.WeakAssembliesAliveAfterGc}/" +
                $"{retainReport?.Checkpoints.LastOrDefault()?.WeakAssembliesTracked}, " +
                $"acceptance={string.Join("; ", retainReport?.Acceptance?.FailureReasons ?? [])}\n" +
                $"STDOUT:\n{retain.Stdout}\nSTDERR:\n{retain.Stderr}");
            Assert.NotNull(retainReport);
            Assert.False(retainReport.StoppedEarly);
            Assert.NotNull(retainReport.Acceptance);
            Assert.True(retainReport.Acceptance!.Passed, string.Join("; ", retainReport.Acceptance.FailureReasons));
            Assert.Equal(5, retainReport.Checkpoints[^1].LiveCollectibleDynamicAssemblies);
            Assert.Equal(0, retainReport.Checkpoints[^1].WeakAssembliesAliveAfterGc);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }
            }
        }
    }

    private static string ResolveBenchmarksAssembly()
    {
        var configurations = new[]
        {
            BuildArtifactLocator.Configuration,
            BuildArtifactLocator.Configuration == "Release" ? "Debug" : "Release"
        };
        foreach (var configuration in configurations)
        {
            var candidate = Path.Combine(
                BuildArtifactLocator.RepositoryRoot,
                "Old8Lang.Benchmarks",
                "bin",
                configuration,
                "net10.0",
                "Old8Lang.Benchmarks.dll");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("未找到 Old8Lang.Benchmarks.dll，请先构建测试配置。");
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunCompileChurnAsync(string[] args)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = BuildArtifactLocator.RepositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(ResolveBenchmarksAssembly());
        startInfo.ArgumentList.Add("--compile-churn");
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("无法启动 compile-churn 独立进程。");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        var waitTask = process.WaitForExitAsync();
        var completed = await Task.WhenAny(waitTask, Task.Delay(TimeSpan.FromSeconds(90)));
        if (completed != waitTask)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            var timeoutOut = await stdoutTask;
            var timeoutErr = await stderrTask;
            Assert.Fail($"compile-churn 独立进程超过 90 秒未退出。\nSTDOUT:\n{timeoutOut}\nSTDERR:\n{timeoutErr}");
        }

        return (process.ExitCode, await stdoutTask, await stderrTask);
    }
}
