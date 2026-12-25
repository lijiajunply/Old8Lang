using System.Text.Json;
using Old8Lang.Benchmarks.Benchmarks.Interpreter.Sampling;
using Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;
using Old8Lang.Benchmarks.Entry;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Tests.Integration.Benchmarks;

public class InterpreterSamplingFoundationTests
{
    private static Old8Host CreateHost()
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        return builder.Build();
    }
    private sealed class SyntheticClock : ISampleClock
    {
        public double TicksPerMs { get; init; } = 1000;

        public long Now { get; private set; }

        public long GetTimestamp()
        {
            Now++;
            return Now;
        }

        public double GetElapsedMilliseconds(long startTimestamp, long endTimestamp) =>
            (endTimestamp - startTimestamp) / TicksPerMs;

        public void AdvanceMs(double milliseconds) =>
            Now += (long)Math.Round(milliseconds * TicksPerMs);
    }

    private sealed class AllocationStageTimer(StageSlice slice) : IStageTimer
    {
        private int _calls;

        public StageSlice Measure(Action action)
        {
            _calls++;
            action();
            return _calls == 1 ? slice : slice with { AllocatedBytes = null };
        }
    }

    private static InterpreterSample Sample(
        string stage,
        InterpreterProbeScenario probe,
        int processId,
        int sampleIndex,
        double elapsedMs,
        long? allocatedBytes,
        int batch = 1,
        string? error = null,
        string? actual = null) =>
        new(
            InterpreterSample.CurrentSchemaVersion,
            processId,
            sampleIndex,
            stage,
            probe.Name,
            probe.SourceId,
            elapsedMs,
            allocatedBytes,
            probe.Operations,
            probe.ExpectedResult,
            actual ?? probe.ExpectedResult,
            error,
            batch);

    private static InterpreterProcessCapture Capture(
        string stage,
        InterpreterProbeScenario probe,
        int processIndex,
        int rounds,
        Func<int, double> elapsed,
        Func<int, long?> allocated,
        int batch = 1,
        int warmup = 0,
        bool allocationSupported = true,
        string? error = null) =>
        new(
            InterpreterSamplingCatalog.SchemaVersion,
            stage,
            probe.Name,
            probe.SourceId,
            processIndex,
            1000 + processIndex,
            "synthetic",
            warmup,
            rounds,
            batch,
            0.001,
            true,
            allocationSupported,
            "Synthetic",
            ".NET test",
            "test-os",
            "Arm64",
            10,
            error,
            [.. Enumerable.Range(0, rounds).Select(index =>
                Sample(stage, probe, 1000 + processIndex, index, elapsed(index), allocated(index), batch))]);

    private static InterpreterExpectedGroup Group(
        string stage,
        InterpreterProbeScenario probe,
        int processes = 5,
        int rounds = 3,
        int warmup = 0) =>
        new(stage, probe.Name, probe.SourceId, processes, rounds, warmup);

    private static InterpreterReportEnvironment TestEnvironment(
        string os = "macOS",
        string osArch = "Arm64",
        string processArch = "Arm64",
        int processors = 10,
        string framework = ".NET 10.0",
        string runtime = "10.0.0") =>
        new(DateTime.UnixEpoch, "commit", "(clean)", "Release", os, osArch, processArch,
            processors, framework, runtime, "test");

    private static InterpreterScenarioSummary Summary(
        string stage,
        string scenario,
        string sourceId,
        double medianMs,
        double madMs,
        int batch = 1,
        long operations = 1) =>
        new(
            stage,
            scenario,
            sourceId,
            "Synthetic",
            operations,
            "op",
            1,
            1,
            batch,
            [medianMs],
            medianMs,
            madMs,
            InterpreterSamplingCatalog.ReportedUnit(stage),
            InterpreterSamplingCatalog.ReportedValue(stage, medianMs),
            InterpreterSamplingCatalog.ReportedValue(stage, madMs),
            medianMs / operations,
            madMs / operations,
            [null],
            null,
            null,
            0,
            false,
            true);

    private static InterpreterSamplingReport Report(
        InterpreterReportEnvironment environment,
        params InterpreterScenarioSummary[] summaries) =>
        new(
            InterpreterSamplingCatalog.SchemaVersion,
            "synthetic",
            DateTime.UnixEpoch,
            environment,
            new InterpreterReportParameters(0, 1, 1, 1, null, "synthetic"),
            [],
            summaries,
            []);

    [Fact]
    public void SynchronousMeasurement_UsesInjectedClockAndKeepsAllocationNullSemantics()
    {
        var clock = new SyntheticClock();
        var slice = SynchronousMeasurement.Measure(clock, () => clock.AdvanceMs(2.0));

        Assert.Equal(2.001, slice.ElapsedMs, 6);
        Assert.True(slice.AllocationSupported);
        Assert.NotNull(slice.AllocatedBytes);

        var unsupported = SynchronousMeasurement.Measure(clock, static () => { }, allocationSupported: false);
        Assert.Null(unsupported.AllocatedBytes);
        Assert.False(unsupported.AllocationSupported);

        var executed = false;
        var crossThread = SynchronousMeasurement.TryMeasureAllocationOnThread(
            originThreadId: -1,
            () => executed = true);
        Assert.True(executed);
        Assert.Null(crossThread);

        var allocated = SynchronousMeasurement.Measure(clock, static () =>
        {
            var bytes = new byte[128];
            GC.KeepAlive(bytes);
        });
        Assert.True(allocated.AllocatedBytes is >= 128);
    }

    [Fact]
    public void BatchCalibrator_RecordsBatchAndEmptyOverheadAndFlagsZeroResolution()
    {
        var clock = new SyntheticClock();
        var calibration = BatchCalibrator.Calibrate(clock, batch => batch * 0.05);

        Assert.Equal(4, calibration.Batch);
        Assert.Equal([1, 2, 4], calibration.Steps.Select(static step => step.Batch));
        Assert.Equal(0.2, calibration.LastBatchElapsedMs, 6);
        Assert.Equal(0.001, calibration.EmptyTimerOverheadMs, 6);
        Assert.True(calibration.ResolutionSufficient);

        var flat = BatchCalibrator.Calibrate(clock, static _ => 0, maxBatch: 16);
        Assert.Equal(16, flat.Batch);
        Assert.Equal([1, 2, 4, 8, 16], flat.Steps.Select(static step => step.Batch));
        Assert.False(flat.ResolutionSufficient);

        Assert.Throws<ArgumentOutOfRangeException>(() => BatchCalibrator.Calibrate(clock, static _ => 1, maxBatch: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => BatchCalibrator.Calibrate(clock, static _ => 1, minimumBatchMs: 0));
    }

    [Fact]
    public void SamplingProbes_RealClockKeepIsolationAndMeasureAllocation()
    {
        var host = CreateHost();
        var clock = new StopwatchSampleClock();
        var scenario = new InterpreterProbeScenario("SmallArithmetic", "result:int <- 6 * 7", "result", "42");
        var pid = Environment.ProcessId;

        var create = InterpreterSamplingProbes.RunCreateInterpreter(
            host, InterpreterProbeScenarios.CreateInterpreter, clock, 2, pid, 0);
        Assert.Null(create.Error);
        Assert.Equal("S1", create.Stage);
        Assert.Equal("42", create.Actual);
        Assert.Equal(2, create.Batch);
        Assert.True(create.ElapsedMs > 0);
        Assert.NotNull(create.AllocatedBytes);
        Assert.True(create.AllocatedBytes >= 0);

        var build = InterpreterSamplingProbes.RunBuild(host, scenario, clock, 2, pid, 1);
        var first = InterpreterSamplingProbes.RunFirstExecution(host, scenario, clock, 2, pid, 2);
        var reuseProbe = ReusedAstSamplingProbe.Create(host, scenario, warmupRounds: 1);
        var reuse = reuseProbe.RunSample(clock, 2, pid, 3);
        var session = InterpreterSessionSamplingProbe.Run(
            host, InterpreterSessionScenarios.Shadowing.Name, clock, 1, pid, 4);

        Assert.Null(build.Error);
        Assert.Equal("S2", build.Stage);
        Assert.Equal("42", build.Actual);
        Assert.Equal(2, build.Batch);
        Assert.NotNull(build.AllocatedBytes);

        Assert.Null(first.Error);
        Assert.Equal("S3", first.Stage);
        Assert.Equal("42", first.Actual);
        Assert.Equal(2, first.Batch);
        Assert.NotNull(first.AllocatedBytes);

        Assert.Null(reuse.Error);
        Assert.Equal("S4", reuse.Stage);
        Assert.Equal("42", reuse.Actual);
        Assert.Equal(2, reuse.Batch);
        Assert.NotNull(reuse.AllocatedBytes);

        Assert.Null(session.Error);
        Assert.Equal("S5", session.Stage);
        Assert.Equal("6;value=10", session.Actual);
        Assert.NotNull(session.AllocatedBytes);
    }

    [Fact]
    public void SessionProbe_AccumulatesAllocationAndPropagatesNull()
    {
        var host = CreateHost();
        var scenario = InterpreterSessionScenarios.Shadowing;
        var shadow = InterpreterSessionProbes.RunShadowingProbe(
            host, new AllocationStageTimer(new StageSlice(1.0, 64)), processId: 7001, sampleIndex: 0);
        Assert.Equal(64, shadow.AllocatedBytes);

        var recovery = InterpreterSessionProbes.RunExceptionRecoveryProbe(
            host, new AllocationStageTimer(new StageSlice(1.0, 64)), processId: 7001, sampleIndex: 0);
        Assert.Null(recovery.AllocatedBytes);
        Assert.Equal("5;threw;12;state=12", recovery.Actual);
        Assert.Equal(1, scenario.Operations);
    }

    [Fact]
    public void Aggregate_ValidSyntheticCaptures_ComputesMedianMadAndRecomputesFromRawSamples()
    {
        var probe = InterpreterProbeScenarios.CreateInterpreter;
        var captures = Enumerable.Range(0, 5).Select(process => Capture(
                "S1", probe, process, 3,
                sample => process + 1 + sample,
                sample => (process + 1) * 100 + sample))
            .ToList();
        var result = InterpreterReportAggregator.Aggregate(
            captures,
            [Group("S1", probe)],
            rawFiles: ["raw/p0.json"],
            label: "unit",
            environment: TestEnvironment(),
            parameters: new InterpreterReportParameters(0, 3, 5, 3, null, "unit"));

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        var report = Assert.IsType<InterpreterSamplingReport>(result.Report);
        var summary = Assert.Single(report.Summaries);
        Assert.Equal([2.0, 3.0, 4.0, 5.0, 6.0], summary.ProcessMediansMs);
        Assert.Equal(4.0, summary.MedianMs);
        Assert.Equal(1.0, summary.MadMs);
        Assert.Equal("us/instance", summary.ReportedUnit);
        Assert.Equal(4000.0, summary.ReportedMedian);
        Assert.Equal(1000.0, summary.ReportedMad);
        Assert.Equal(301.0, summary.MedianAllocatedBytes);
        Assert.Equal(15, report.Samples.Count);

        var recomputed = report.Samples
            .GroupBy(static sample => sample.ProcessId)
            .Select(static group => InterpreterStatistics.Median(
                [.. group.Select(static sample => sample.ElapsedMs)]))
            .ToList();
        Assert.Equal(summary.ProcessMediansMs, recomputed);
        Assert.Equal(summary.MedianMs, InterpreterStatistics.Median(recomputed));
        Assert.Equal(summary.MadMs, InterpreterStatistics.MedianAbsoluteDeviation(recomputed));

        var json = JsonSerializer.Serialize(report);
        var roundTrip = JsonSerializer.Deserialize<InterpreterSamplingReport>(json);
        Assert.NotNull(roundTrip);
        Assert.Equal(15, roundTrip.Samples.Count);
        Assert.Equal(summary.MedianMs, roundTrip.Summaries[0].MedianMs);
    }

    [Fact]
    public void Aggregate_NullAllocationStaysNullInSummaryAndJson()
    {
        var probe = InterpreterProbeScenarios.CreateInterpreter;
        var allNull = Enumerable.Range(0, 5).Select(process => Capture(
                "S1", probe, process, 2, sample => 1 + sample + process, static _ => null))
            .ToList();
        var result = InterpreterReportAggregator.Aggregate(allNull, [Group("S1", probe, rounds: 2)]);
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        var report = result.Report!;
        var summary = Assert.Single(report.Summaries);
        Assert.Null(summary.MedianAllocatedBytes);
        Assert.Null(summary.MedianAllocatedBytesPerOperation);
        Assert.All(summary.ProcessMedianAllocatedBytes, static value => Assert.Null(value));
        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        Assert.Contains("\"MedianAllocatedBytes\": null", json, StringComparison.Ordinal);
        Assert.Contains("\"AllocatedBytes\": null", json, StringComparison.Ordinal);

        var mixed = Enumerable.Range(0, 5).Select(process => Capture(
                "S1", probe, process, 2, sample => 1 + sample + process,
                sample => process == 2 ? null : 10 + sample))
            .ToList();
        var mixedResult = InterpreterReportAggregator.Aggregate(mixed, [Group("S1", probe, rounds: 2)]);
        Assert.True(mixedResult.IsValid);
        Assert.Null(mixedResult.Report!.Summaries[0].MedianAllocatedBytes);
    }

    [Fact]
    public void Aggregate_RejectsMissingDuplicateFailedAndMalformedInputs()
    {
        var probe = InterpreterProbeScenarios.CreateInterpreter;
        var captures = Enumerable.Range(0, 5).Select(process => Capture(
                "S1", probe, process, 3, sample => 1 + sample + process, static sample => 10 + sample))
            .ToList();
        var group = Group("S1", probe);
        var missingProcess = InterpreterReportAggregator.Aggregate([.. captures.Take(4)], [group]);
        Assert.False(missingProcess.IsValid);
        Assert.Null(missingProcess.Report);
        Assert.Contains(missingProcess.Errors, static error => error.Contains("进程样本数量不匹配", StringComparison.Ordinal));
        var duplicateIndex = new List<InterpreterProcessCapture>(captures);
        duplicateIndex[4] = captures[0];
        var duplicate = InterpreterReportAggregator.Aggregate(duplicateIndex, [group]);
        Assert.False(duplicate.IsValid);
        Assert.Contains(duplicate.Errors, static error => error.Contains("进程序号重复", StringComparison.Ordinal));
        var truncated = captures.ToList();
        var first = truncated[0];
        truncated[0] = first with { Samples = [.. first.Samples.Take(2)] };
        var missingSample = InterpreterReportAggregator.Aggregate(truncated, [group]);
        Assert.False(missingSample.IsValid);
        Assert.Contains(missingSample.Errors, static error => error.Contains("样本数量不匹配", StringComparison.Ordinal));
        var failedSample = captures.ToList();
        var failedBase = failedSample[1];
        var broken = failedBase.Samples.ToList();
        broken[1] = broken[1] with { Error = "boom" };
        failedSample[1] = failedBase with { Samples = broken };
        var failed = InterpreterReportAggregator.Aggregate(failedSample, [group]);
        Assert.False(failed.IsValid);
        Assert.Contains(failed.Errors, static error => error.Contains("失败：boom", StringComparison.Ordinal));
        var failedProcess = captures.ToList();
        failedProcess[2] = failedProcess[2] with { Error = "child crashed" };
        var processFailure = InterpreterReportAggregator.Aggregate(failedProcess, [group]);
        Assert.False(processFailure.IsValid);
        Assert.Contains(processFailure.Errors, static error => error.Contains("进程样本", StringComparison.Ordinal));
        var wrongResult = captures.ToList();
        var wrongCapture = wrongResult[3];
        var wrongSamples = wrongCapture.Samples.ToList();
        wrongSamples[0] = wrongSamples[0] with { Actual = "41" };
        wrongResult[3] = wrongCapture with { Samples = wrongSamples };
        var mismatch = InterpreterReportAggregator.Aggregate(wrongResult, [group]);
        Assert.False(mismatch.IsValid);
        Assert.Contains(mismatch.Errors, static error => error.Contains("结果不符", StringComparison.Ordinal));
        var mixedBatch = Enumerable.Range(0, 5).Select(process => Capture(
                "S1", probe, process, 3, sample => 1 + sample + process, static sample => 10 + sample,
                batch: process == 4 ? 2 : 1))
            .ToList();
        var batchResult = InterpreterReportAggregator.Aggregate(mixedBatch, [group]);
        Assert.False(batchResult.IsValid);
        Assert.Contains(batchResult.Errors, static error => error.Contains("批量不一致", StringComparison.Ordinal));
        var wrongSource = captures.ToList();
        wrongSource[0] = wrongSource[0] with { SourceId = "not-the-source" };
        var sourceResult = InterpreterReportAggregator.Aggregate(wrongSource, [group]);
        Assert.False(sourceResult.IsValid);
        Assert.Contains(sourceResult.Errors, static error => error.Contains("源码标识", StringComparison.Ordinal));
        var wrongGroup = group with { SourceId = "other-source" };
        var groupResult = InterpreterReportAggregator.Aggregate(captures, [wrongGroup]);
        Assert.False(groupResult.IsValid);
        Assert.Contains(groupResult.Errors, static error => error.Contains("源码标识与场景目录不符", StringComparison.Ordinal));
        var wrongRounds = InterpreterReportAggregator.Aggregate(captures, [group with { Rounds = 2 }]);
        Assert.False(wrongRounds.IsValid);
        Assert.Contains(wrongRounds.Errors, static error => error.Contains("正式轮数不匹配", StringComparison.Ordinal));
        var loadError = InterpreterReportAggregator.Aggregate(captures, [group], loadErrors: ["disk read failed"]);
        Assert.False(loadError.IsValid);
        Assert.Contains("disk read failed", loadError.Errors);
        var empty = InterpreterReportAggregator.Aggregate([], [group]);
        Assert.False(empty.IsValid);
        Assert.Contains(empty.Errors, static error => error.Contains("零发现", StringComparison.Ordinal));
        var noExpected = InterpreterReportAggregator.Aggregate(captures, []);
        Assert.False(noExpected.IsValid);
        Assert.Contains(noExpected.Errors, static error => error.Contains("缺少预期采样组", StringComparison.Ordinal));
    }
    [Fact]
    public void ReportComparer_MarksUncomparableMachinesSourcesAndNoiseThresholds()
    {
        var probe = InterpreterProbeScenarios.CreateInterpreter;
        var baseline = Report(TestEnvironment(), Summary("S1", probe.Name, probe.SourceId, 100, 1));
        var same = InterpreterReportComparer.Compare(
            baseline,
            Report(TestEnvironment(), Summary("S1", probe.Name, probe.SourceId, 100, 1)));
        Assert.True(same.IsComparable);
        var sameScenario = Assert.Single(same.Scenarios);
        Assert.True(sameScenario.IsComparable);
        Assert.False(sameScenario.IsUnstable);
        var differentMachine = InterpreterReportComparer.Compare(
            baseline,
            Report(TestEnvironment(processors: 8), Summary("S1", probe.Name, probe.SourceId, 100, 1)));
        Assert.False(differentMachine.IsComparable);
        Assert.Contains(differentMachine.Reasons, static reason => reason.Contains("机器或运行时环境不同", StringComparison.Ordinal));
        var differentSource = InterpreterReportComparer.Compare(
            baseline,
            Report(TestEnvironment(), Summary("S1", probe.Name, "another-source", 100, 1)));
        Assert.False(differentSource.IsComparable);
        Assert.False(Assert.Single(differentSource.Scenarios).IsComparable);
        var differentBatch = InterpreterReportComparer.Compare(
            baseline,
            Report(TestEnvironment(), Summary("S1", probe.Name, probe.SourceId, 100, 1, batch: 2)));
        Assert.False(differentBatch.IsComparable);
        Assert.False(Assert.Single(differentBatch.Scenarios).IsComparable);
        var differentMedian = InterpreterReportComparer.Compare(
            baseline,
            Report(TestEnvironment(), Summary("S1", probe.Name, probe.SourceId, 112, 1)));
        var medianScenario = Assert.Single(differentMedian.Scenarios);
        Assert.True(differentMedian.IsComparable);
        Assert.True(medianScenario.IsUnstable);
        Assert.Equal(12, medianScenario.MedianDifferencePercent!.Value, 6);
        var noisy = InterpreterReportComparer.Compare(
            baseline,
            Report(TestEnvironment(), Summary("S1", probe.Name, probe.SourceId, 100, 6)));
        Assert.True(Assert.Single(noisy.Scenarios).IsUnstable);
        var zeroMedian = InterpreterReportComparer.Compare(
            baseline,
            Report(TestEnvironment(), Summary("S1", probe.Name, probe.SourceId, 0, 1)));
        var zeroScenario = Assert.Single(zeroMedian.Scenarios);
        Assert.True(zeroScenario.IsUnstable);
        Assert.Contains(zeroScenario.Reasons, static reason => reason.Contains("精度不足", StringComparison.Ordinal));
        var differentScenarios = InterpreterReportComparer.Compare(
            baseline,
            Report(TestEnvironment(), Summary("S1", "OtherScenario", probe.SourceId, 100, 1)));
        Assert.False(differentScenarios.IsComparable);
        Assert.Contains(differentScenarios.Reasons, static reason => reason.Contains("场景集合不同", StringComparison.Ordinal));
    }
    [Fact]
    public void Aggregate_AcceptsS0ProcessLaunchWithNullAllocation()
    {
        var probe = InterpreterSamplingCatalog.S0Probe;
        var capture = new InterpreterProcessCapture(
            InterpreterSamplingCatalog.SchemaVersion, "S0", probe.Name, probe.SourceId,
            0, 4321, "s0", 0, 1, 1, 0, true, false, "Stopwatch",
            ".NET 10.0", "test-os", "Arm64", 10, null,
            [Sample("S0", probe, 4321, 0, 123.5, null)]);
        var result = InterpreterReportAggregator.Aggregate(
            [capture],
            [new InterpreterExpectedGroup("S0", probe.Name, probe.SourceId, 1, 1, 0)]);
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        var summary = Assert.Single(result.Report!.Summaries);
        Assert.Equal("S0", summary.Stage);
        Assert.Equal("ms/process", summary.ReportedUnit);
        Assert.Equal(123.5, summary.MedianMs);
        Assert.False(summary.AllocationSupported);
        Assert.Null(summary.MedianAllocatedBytes);
    }

    [Fact]
    public void SubprocessRunner_RunsRealAppCliAndRejectsWrongOutputNonZeroAndTimeout()
    {
        var appAssembly = InterpreterAppLocator.FindAppAssembly(out var locateError);
        Assert.True(appAssembly is not null, locateError);
        var directory = Path.Combine(Path.GetTempPath(), $"o8-s0-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var script = Path.Combine(directory, "printline_42.old8");
            File.WriteAllText(script, "PrintLine(42)\n");
            var success = InterpreterSubprocessRunner.Run(new InterpreterSubprocessSpec(
                "dotnet", [appAssembly!, "-f", script], directory, 30_000, "42"));
            Assert.True(success.Succeeded, $"{success.Error}; stderr={success.StandardError}");
            Assert.Equal(0, success.ExitCode);
            Assert.Equal("42", InterpreterSubprocessRunner.NormalizeLines(success.StandardOutput));
            Assert.True(success.ProcessId > 0);
            Assert.True(success.ElapsedMs > 0);
            Assert.False(success.TimedOut);

            var shell = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
            string[] EchoArgs = OperatingSystem.IsWindows() ? ["/c", "echo 41"] : ["-c", "echo 41"];
            var mismatch = InterpreterSubprocessRunner.Run(new InterpreterSubprocessSpec(
                shell, EchoArgs, directory, 5_000, "42"));
            Assert.False(mismatch.Succeeded);
            Assert.Contains("标准输出不匹配", mismatch.Error, StringComparison.Ordinal);
            Assert.Contains("41", mismatch.StandardOutput, StringComparison.Ordinal);

            string[] ExitArgs = OperatingSystem.IsWindows() ? ["/c", "exit 3"] : ["-c", "exit 3"];
            var nonZero = InterpreterSubprocessRunner.Run(new InterpreterSubprocessSpec(
                shell, ExitArgs, directory, 5_000, null));
            Assert.False(nonZero.Succeeded);
            Assert.Equal(3, nonZero.ExitCode);
            Assert.Contains("退出码非零", nonZero.Error, StringComparison.Ordinal);

            string[] SleepArgs = OperatingSystem.IsWindows()
                ? ["/c", "ping -n 3 127.0.0.1 > nul"]
                : ["-c", "sleep 2"];
            var timeout = InterpreterSubprocessRunner.Run(new InterpreterSubprocessSpec(
                shell, SleepArgs, directory, 150, null));
            Assert.False(timeout.Succeeded);
            Assert.True(timeout.TimedOut);
            Assert.Contains("超时", timeout.Error, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CliParser_AcceptsReportOptionsAndRejectsInvalidArguments()
    {
        Assert.True(InterpreterReportOptionsParser.TryParse([], out var defaults, out var error));
        Assert.Null(error);
        Assert.Null(defaults!.Filter);
        Assert.Equal(5, defaults.Warmup);
        Assert.Equal(15, defaults.Rounds);
        Assert.Equal("baseline", defaults.Label);
        Assert.Equal(InterpreterReportOptionsParser.DefaultOutputDirectory, defaults.OutputDirectory);

        Assert.True(InterpreterReportOptionsParser.TryParse(
            ["--filter", "ArithmeticLoop_50k", "--warmup", "5", "--rounds", "15", "--out", "out", "--label", "baseline-a"],
            out var parsed, out _));
        Assert.Equal(new InterpreterReportOptions("ArithmeticLoop_50k", 5, 15, "out", "baseline-a"), parsed);

        var invalidCases = new (string[] Args, string Expected)[]
        {
            (["--unknown"], "未知参数"),
            (["--filter"], "缺少取值"),
            (["--filter", ""], "不能为空"),
            (["--warmup", "-1"], "非负整数"),
            (["--warmup", "x"], "非负整数"),
            (["--rounds", "0"], "正整数"),
            (["--rounds", "1.5"], "正整数"),
            (["--out", " "], "不能为空"),
            (["--label", " "], "不能为空"),
            (["--rounds", "5", "--rounds", "6"], "重复")
        };
        foreach (var (args, expected) in invalidCases)
        {
            Assert.False(InterpreterReportOptionsParser.TryParse(args, out var options, out var message));
            Assert.Null(options);
            Assert.Contains(expected, message, StringComparison.Ordinal);
        }

        Assert.Equal(BenchmarkCommand.InterpreterReport, BenchmarkArgumentParser.Parse(["--interpreter-report"]));
        Assert.Equal(BenchmarkCommand.VmTiering, BenchmarkArgumentParser.Parse(["--vm-tiering"]));
        Assert.Equal(BenchmarkCommand.CrossModeReport, BenchmarkArgumentParser.Parse(["--cross-mode-report"]));
        Assert.Equal(
            ["--filter", "ArithmeticLoop_50k", "--warmup", "5"],
            BenchmarkArgumentParser.GetRemainingArgs(
                ["--interpreter-report", "--filter", "ArithmeticLoop_50k", "--warmup", "5"]));

        Assert.Equal(2, InterpreterReportRunner.Run(["--bogus"]));
        Assert.Equal(1, InterpreterReportRunner.Run(["--filter", "NoSuchScenario--"]));
    }
}
