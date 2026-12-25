using Old8Lang.Benchmarks.Benchmarks.Interpreter.Sampling;
using Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Tests.Integration.Benchmarks;

public class InterpreterSamplingBoundaryTests
{
    private sealed class EventClock : ISampleClock
    {
        private const double TicksPerMs = 1_000_000;
        private bool _inWindow;

        public List<string> Events { get; } = [];

        public double NowMs { get; private set; }

        public long GetTimestamp()
        {
            _inWindow = !_inWindow;
            Events.Add(_inWindow ? "window-start" : "window-end");
            return (long)Math.Round(NowMs * TicksPerMs);
        }

        public double GetElapsedMilliseconds(long startTimestamp, long endTimestamp) =>
            (endTimestamp - startTimestamp) / TicksPerMs;

        public void AdvanceMs(double milliseconds) => NowMs += milliseconds;
    }

    private sealed class TraceRecorder
    {
        public EventClock Clock { get; } = new();

        public void Trace(string name)
        {
            Clock.Events.Add(name);
            var delta = name switch
            {
                "prepare" or "read" or "verify" => 10.0,
                "timed-start" or "timed-end" => 1.0,
                _ => 0.0
            };
            Clock.AdvanceMs(delta);
        }
    }

    private static Old8Host CreateHost()
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        return builder.Build();
    }

    private static void AssertWindowBoundaries(IReadOnlyList<string> events)
    {
        Assert.NotEmpty(events);
        Assert.Equal("prepare", events[0]);
        var firstWindowStart = events.ToList().IndexOf("window-start");
        var firstWindowEnd = events.ToList().IndexOf("window-end");
        var lastWindowEnd = events.ToList().LastIndexOf("window-end");
        var firstRead = events.ToList().IndexOf("read");
        var firstVerify = events.ToList().IndexOf("verify");
        Assert.True(firstWindowStart > 0);
        Assert.True(lastWindowEnd > firstWindowStart);
        Assert.True(firstRead > firstWindowEnd);
        Assert.True(firstVerify > firstRead);

        var inWindow = false;
        var windowHasStart = false;
        var windowHasEnd = false;
        var windows = 0;
        foreach (var item in events)
        {
            switch (item)
            {
                case "window-start":
                    Assert.False(inWindow);
                    inWindow = true;
                    windowHasStart = false;
                    windowHasEnd = false;
                    windows++;
                    break;
                case "window-end":
                    Assert.True(inWindow);
                    Assert.True(windowHasStart);
                    Assert.True(windowHasEnd);
                    inWindow = false;
                    break;
                case "prepare":
                case "read":
                case "verify":
                    Assert.False(inWindow);
                    break;
                case "timed-start":
                    Assert.True(inWindow);
                    Assert.False(windowHasStart);
                    windowHasStart = true;
                    break;
                case "timed-end":
                    Assert.True(inWindow);
                    Assert.True(windowHasStart);
                    Assert.False(windowHasEnd);
                    windowHasEnd = true;
                    break;
                default:
                    Assert.Fail($"未知事件：{item}");
                    break;
            }
        }

        Assert.False(inWindow);
        Assert.True(windows > 0);
    }

    private static void AssertSample(
        InterpreterSample sample,
        string stage,
        string actual,
        int batch,
        double expectedElapsedMs)
    {
        Assert.Null(sample.Error);
        Assert.Equal(stage, sample.Stage);
        Assert.Equal(actual, sample.Actual);
        Assert.Equal(batch, sample.Batch);
        Assert.Equal(expectedElapsedMs, sample.ElapsedMs, 6);
    }

    [Fact]
    public void Boundary_S1_PrepareReadVerifyOutsideMeasureAndBatchDivision()
    {
        var host = CreateHost();
        var trace = new TraceRecorder();
        var sample = InterpreterSamplingProbes.RunCreateInterpreter(
            host, InterpreterProbeScenarios.CreateInterpreter, trace.Clock, batch: 4,
            processId: 9001, sampleIndex: 0, trace.Trace);

        AssertSample(sample, "S1", "42", batch: 4, expectedElapsedMs: 2.0 / 4);
        AssertWindowBoundaries(trace.Clock.Events);
    }

    [Fact]
    public void Boundary_S2_PrepareReadVerifyOutsideMeasureAndBatchDivision()
    {
        var host = CreateHost();
        var scenario = new InterpreterProbeScenario("SmallArithmetic", "result:int <- 6 * 7", "result", "42");
        var trace = new TraceRecorder();
        var sample = InterpreterSamplingProbes.RunBuild(
            host, scenario, trace.Clock, batch: 4, processId: 9002, sampleIndex: 0, trace.Trace);

        AssertSample(sample, "S2", "42", batch: 4, expectedElapsedMs: 2.0 / 4);
        AssertWindowBoundaries(trace.Clock.Events);
    }

    [Fact]
    public void Boundary_S3_PrepareReadVerifyOutsideMeasureAndBatchDivision()
    {
        var host = CreateHost();
        var scenario = new InterpreterProbeScenario("SmallArithmetic", "result:int <- 6 * 7", "result", "42");
        var trace = new TraceRecorder();
        var sample = InterpreterSamplingProbes.RunFirstExecution(
            host, scenario, trace.Clock, batch: 4, processId: 9003, sampleIndex: 0, trace.Trace);

        AssertSample(sample, "S3", "42", batch: 4, expectedElapsedMs: 2.0 / 4);
        AssertWindowBoundaries(trace.Clock.Events);
    }

    [Fact]
    public void Boundary_S4_PrepareReadVerifyOutsideMeasureAndBatchDivision()
    {
        var host = CreateHost();
        var scenario = new InterpreterProbeScenario("SmallArithmetic", "result:int <- 6 * 7", "result", "42");
        var reuseProbe = ReusedAstSamplingProbe.Create(host, scenario, warmupRounds: 1);
        var trace = new TraceRecorder();
        var sample = reuseProbe.RunSample(
            trace.Clock, batch: 4, processId: 9004, sampleIndex: 0, trace.Trace);

        AssertSample(sample, "S4", "42", batch: 4, expectedElapsedMs: 2.0 / 4);
        AssertWindowBoundaries(trace.Clock.Events);
    }

    [Fact]
    public void Boundary_S5_AllSessionScenariosKeepWindowsAndDivideBatch()
    {
        var host = CreateHost();
        var cases = new[]
        {
            (Scenario: InterpreterSessionScenarios.Shadowing, Batch: 3, ExpectedMs: 2.0),
            (Scenario: InterpreterSessionScenarios.ExceptionRecovery, Batch: 2, ExpectedMs: 6.0),
            (Scenario: InterpreterSessionScenarios.Accumulator, Batch: 2, ExpectedMs: 200.0)
        };
        var pid = 9005;
        foreach (var item in cases)
        {
            var trace = new TraceRecorder();
            var sample = InterpreterSessionSamplingProbe.Run(
                host, item.Scenario.Name, trace.Clock, item.Batch, pid, 0, trace.Trace);

            AssertSample(sample, "S5", item.Scenario.ExpectedResult, item.Batch, item.ExpectedMs);
            AssertWindowBoundaries(trace.Clock.Events);
        }
    }

    [Fact]
    public void Statistics_FixedSample1234100_HasMedian3AndMad1()
    {
        double[] values = [1, 2, 3, 4, 100];
        Assert.Equal(3.0, InterpreterStatistics.Median(values));
        Assert.Equal(1.0, InterpreterStatistics.MedianAbsoluteDeviation(values));
        double[] reversed = [.. values.Reverse()];
        Assert.Equal(3.0, InterpreterStatistics.Median(reversed));
        Assert.Equal(1.0, InterpreterStatistics.MedianAbsoluteDeviation(reversed));
    }

    private static InterpreterProcessCapture FixedCapture(
        InterpreterProbeScenario probe,
        int processIndex,
        double elapsedMs,
        int batch = 1)
    {
        var processId = 7000 + processIndex;
        var sample = new InterpreterSample(
            InterpreterSample.CurrentSchemaVersion,
            processId,
            0,
            "S1",
            probe.Name,
            probe.SourceId,
            elapsedMs,
            100 + processIndex,
            probe.Operations,
            probe.ExpectedResult,
            probe.ExpectedResult,
            null,
            batch);
        return new InterpreterProcessCapture(
            InterpreterSamplingCatalog.SchemaVersion,
            "S1",
            probe.Name,
            probe.SourceId,
            processIndex,
            processId,
            "fixed-1234100",
            0,
            1,
            batch,
            0.001,
            true,
            true,
            "Synthetic",
            ".NET test",
            "test-os",
            "Arm64",
            10,
            null,
            [sample]);
    }

    [Fact]
    public void Aggregate_FixedProcessMedians1234100_RecomputesMedian3AndMad1()
    {
        var probe = InterpreterProbeScenarios.CreateInterpreter;
        double[] values = [1.0, 2.0, 3.0, 4.0, 100.0];
        var captures = values.Select((value, index) => FixedCapture(probe, index, value)).ToList();
        var result = InterpreterReportAggregator.Aggregate(
            captures,
            [new InterpreterExpectedGroup("S1", probe.Name, probe.SourceId, 5, 1, 0)],
            rawFiles: ["raw/fixed.json"],
            label: "fixed-1234100",
            environment: new InterpreterReportEnvironment(
                DateTime.UnixEpoch, "commit", "(clean)", "Release", "test-os", "Arm64", "Arm64",
                10, ".NET test", "10.0.0", "test"),
            parameters: new InterpreterReportParameters(0, 1, 5, 0, null, "fixed-1234100"));

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        var summary = Assert.Single(result.Report!.Summaries);
        Assert.Equal(values, summary.ProcessMediansMs);
        Assert.Equal(3.0, summary.MedianMs);
        Assert.Equal(1.0, summary.MadMs);
        var recomputed = result.Report!.Samples
            .GroupBy(static sample => sample.ProcessId)
            .Select(static group => InterpreterStatistics.Median(
                [.. group.Select(static sample => sample.ElapsedMs)]))
            .ToList();
        Assert.Equal(3.0, InterpreterStatistics.Median(recomputed));
        Assert.Equal(1.0, InterpreterStatistics.MedianAbsoluteDeviation(recomputed));
    }

    private static InterpreterSample CoordinatorSample(int batch, double perIterationMs, string? error = null) =>
        new(
            InterpreterSample.CurrentSchemaVersion,
            1234,
            -1,
            "S1",
            InterpreterProbeScenarios.CreateInterpreter.Name,
            InterpreterProbeScenarios.CreateInterpreter.SourceId,
            perIterationMs,
            null,
            InterpreterProbeScenarios.CreateInterpreter.Operations,
            InterpreterProbeScenarios.CreateInterpreter.ExpectedResult,
            InterpreterProbeScenarios.CreateInterpreter.ExpectedResult,
            error,
            batch);

    [Fact]
    public void BatchCoordinator_WarmsUpBeforeCalibrationAndReusesUnifiedBatch()
    {
        var clock = new EventClock();
        var observedBatches = new List<int>();
        var metadata = InterpreterBatchCoordinator.Calibrate(
            clock,
            batch =>
            {
                observedBatches.Add(batch);
                return CoordinatorSample(batch, 0.05);
            },
            warmupRounds: 2);

        Assert.Equal([1, 1, 1, 2, 4], observedBatches);
        Assert.Equal(4, metadata.Batch);
        Assert.Equal([1, 2, 4], metadata.Steps.Select(static step => step.Batch));
        Assert.True(metadata.ResolutionSufficient);

        var lockedObserved = new List<int>();
        var locked = InterpreterBatchCoordinator.Calibrate(
            clock,
            batch =>
            {
                lockedObserved.Add(batch);
                return CoordinatorSample(batch, 0.05);
            },
            warmupRounds: 2,
            lockedBatch: 8);
        Assert.Equal([1, 1, 8], lockedObserved);
        Assert.Equal(8, locked.Batch);
        Assert.Equal([8], locked.Steps.Select(static step => step.Batch));
    }

    [Fact]
    public void BatchCoordinator_FailsClosedOnInvalidAndFailedProbes()
    {
        var clock = new EventClock();
        Assert.Throws<ArgumentOutOfRangeException>(() => InterpreterBatchCoordinator.Calibrate(
            clock, static batch => CoordinatorSample(batch, 0.05), warmupRounds: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => InterpreterBatchCoordinator.Calibrate(
            clock, static batch => CoordinatorSample(batch, 0.05), warmupRounds: 1, lockedBatch: 0));
        Assert.Throws<InvalidOperationException>(() => InterpreterBatchCoordinator.Calibrate(
            clock, static batch => CoordinatorSample(batch, 0.05, "boom"), warmupRounds: 1));
        Assert.Throws<InvalidOperationException>(() => InterpreterBatchCoordinator.Calibrate(
            clock,
            batch => batch == 1
                ? CoordinatorSample(batch, 0.05)
                : CoordinatorSample(batch, double.NaN),
            warmupRounds: 1));
    }

    [Fact]
    public void CliBatchOption_AcceptsPositiveLockAndRejectsInvalidAndLockMismatch()
    {
        Assert.True(InterpreterReportOptionsParser.TryParse(["--batch", "64"], out var parsed, out var error));
        Assert.Null(error);
        Assert.Equal(64, parsed!.LockedBatch);
        foreach (var args in new[]
                 {
                     new[] { "--batch", "0" },
                     ["--batch", "-2"],
                     ["--batch", "x"],
                     ["--batch", "1", "--batch", "2"]
                 })
        {
            Assert.False(InterpreterReportOptionsParser.TryParse(args, out var invalid, out var message));
            Assert.Null(invalid);
            Assert.Contains("batch", message, StringComparison.Ordinal);
        }

        var probe = InterpreterProbeScenarios.CreateInterpreter;
        var captures = Enumerable.Range(0, 5)
            .Select(index => FixedCapture(probe, index, 1 + index, batch: 2))
            .ToList();
        var group = new InterpreterExpectedGroup("S1", probe.Name, probe.SourceId, 5, 1, 0);
        var mismatch = InterpreterReportAggregator.Aggregate(
            captures,
            [group],
            parameters: new InterpreterReportParameters(0, 1, 5, 0, null, "lock", 4));
        Assert.False(mismatch.IsValid);
        Assert.Contains(mismatch.Errors, static item => item.Contains("批量与锁定值不一致", StringComparison.Ordinal));
        var matched = InterpreterReportAggregator.Aggregate(
            captures,
            [group],
            parameters: new InterpreterReportParameters(0, 1, 5, 0, null, "lock", 2));
        Assert.True(matched.IsValid, string.Join("; ", matched.Errors));
    }

    [Fact]
    public void ChildEntry_RejectsMissingOrInvalidLockedBatchMetadata()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"o8-child-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var resultPath = Path.Combine(directory, "capture.json");
            string[] baseArgs =
            [
                "--child", "--stage", "S1", "--scenario", "CreateInterpreter",
                "--process-index", "0", "--warmup", "0", "--rounds", "1",
                "--empty-overhead-ms", "0", "--resolution-sufficient", "true",
                "--result", resultPath
            ];
            Assert.NotEqual(0, InterpreterReportRunner.Run(baseArgs));
            Assert.False(File.Exists(resultPath));
            Assert.NotEqual(0, InterpreterReportRunner.Run([.. baseArgs, "--batch", "0"]));
            Assert.False(File.Exists(resultPath));
            Assert.NotEqual(0, InterpreterReportRunner.Run([.. baseArgs, "--batch", "1", "--resolution-sufficient", "maybe"]));
            Assert.False(File.Exists(resultPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
