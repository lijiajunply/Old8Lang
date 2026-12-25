using System.Text.Json;
using Old8Lang.Benchmarks.Benchmarks.CrossMode;
using Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Tests.Integration.Benchmarks;

public class InterpreterVerificationFoundationTests
{
    private static Old8Host CreateHost()
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        return builder.Build();
    }

    private sealed class SyntheticStageTimer : IStageTimer
    {
        public double SliceMs { get; init; } = 1.25;

        public int MeasureCalls { get; private set; }

        public List<string> Events { get; } = [];

        public StageSlice Measure(Action action)
        {
            MeasureCalls++;
            Events.Add("begin");
            try
            {
                action();
            }
            finally
            {
                Events.Add("end");
            }

            return new StageSlice(SliceMs);
        }
    }

    [Fact]
    public void CreateProbe_IsolatesPreviousUserVariableAndRecordsFixedSlice()
    {
        var host = CreateHost();
        var timer = new SyntheticStageTimer { SliceMs = 3.5 };

        var sample = InterpreterStageProbes.RunCreateInterpreterProbe(
            host, timer, processId: 4242, sampleIndex: 0);

        Assert.Equal(["begin", "end"], timer.Events);
        Assert.Equal(1, timer.MeasureCalls);
        Assert.Equal(3.5, sample.ElapsedMs);
        Assert.Equal("42", sample.Actual);
        Assert.Equal("42", sample.Expected);
        Assert.Null(sample.AllocatedBytes);
        Assert.Null(sample.Error);
        Assert.Equal("S1", sample.Stage);
        Assert.Equal(
            "42",
            sample.Actual);
        var errors = InterpreterVerificationValidator.ValidateSample(
            sample, InterpreterProbeScenarios.CreateInterpreter);
        Assert.Empty(errors);
        Assert.Equal(
            InterpreterProbeScenarios.CreateInterpreter.SourceId,
            sample.SourceId);
    }

    [Fact]
    public void BuildProbe_RunsRealSourceAndVerifiesSideEffect()
    {
        var host = CreateHost();
        var scenario = new InterpreterProbeScenario(
            Name: "BuildWithOutput",
            SourceCode: "total:int <- 6 * 7\nPrintLine(total)",
            ResultVariable: "total",
            ExpectedResult: "42",
            ExpectedOutput: "42\n");
        var timer = new SyntheticStageTimer { SliceMs = 2.5 };

        var sample = InterpreterStageProbes.RunBuildProbe(
            host, scenario, timer, processId: 4243, sampleIndex: 0);

        Assert.Null(sample.Error);
        Assert.Equal("42", sample.Actual);
        Assert.Equal("S2", sample.Stage);
        Assert.Equal(2.5, sample.ElapsedMs);
        Assert.Equal(1, timer.MeasureCalls);
        Assert.Empty(InterpreterVerificationValidator.ValidateSample(sample, scenario));
    }

    [Fact]
    public void FirstExecutionProbe_UsesFreshAstPerSample()
    {
        var host = CreateHost();
        var scenario = new InterpreterProbeScenario(
            Name: "FirstExecutionWithOutput",
            SourceCode: "result:int <- 19 + 23\nPrintLine(result)",
            ResultVariable: "result",
            ExpectedResult: "42",
            ExpectedOutput: "42\n");
        var timer = new SyntheticStageTimer { SliceMs = 4.0 };

        var first = InterpreterStageProbes.RunFirstExecutionProbe(
            host, scenario, timer, processId: 4244, sampleIndex: 0);
        var second = InterpreterStageProbes.RunFirstExecutionProbe(
            host, scenario, timer, processId: 4244, sampleIndex: 1);

        Assert.Null(first.Error);
        Assert.Null(second.Error);
        Assert.Equal("S3", first.Stage);
        Assert.Equal(4.0, first.ElapsedMs);
        Assert.Equal(4.0, second.ElapsedMs);
        Assert.Equal(2, timer.MeasureCalls);
        var validation = InterpreterVerificationValidator.ValidateRun(
            "first-execution", [first, second], [scenario], expectedSampleCount: 2);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors));
        var report = Assert.IsType<ValidatedInterpreterRun>(validation.Report);
        Assert.Equal(2, report.Samples.Count);
    }

    [Fact]
    public void ReuseAstProbe_WarmsUpSeparatelyAndBindingProbeReturnsExpectedSequence()
    {
        var host = CreateHost();
        var scenario = new InterpreterProbeScenario(
            Name: "ReuseAstLoop",
            SourceCode: """
                total:int <- 0
                i:int <- 0
                while i < 5 {
                    total <- total + i
                    i <- i + 1
                }
                """,
            ResultVariable: "total",
            ExpectedResult: "10",
            Operations: 5);
        var probe = ReusedAstProbe.Create(host, scenario, warmupRounds: 2);
        var timer = new SyntheticStageTimer { SliceMs = 1.75 };

        var first = probe.RunSample(timer, processId: 4245, sampleIndex: 0);
        var second = probe.RunSample(timer, processId: 4245, sampleIndex: 1);

        Assert.Null(first.Error);
        Assert.Null(second.Error);
        Assert.Equal("10", first.Actual);
        Assert.Equal("10", second.Actual);
        Assert.Equal("S4", first.Stage);
        Assert.Equal(1.75, first.ElapsedMs);
        Assert.Equal(1.75, second.ElapsedMs);
        Assert.Equal(2, timer.MeasureCalls);
        Assert.Empty(InterpreterVerificationValidator.ValidateSample(first, scenario));

        var binding = ReusedAstProbe.RunBindingIsolation(host);
        Assert.True(binding.Passed, binding.Error);
        Assert.Equal("11,29,11", binding.Expected);
        Assert.Equal("11,29,11", binding.Actual);
        Assert.Null(binding.Error);
    }

    [Fact]
    public void SessionAccumulator_ResetsEachBatchAndMatchesFullSequence()
    {
        var host = CreateHost();
        var scenario = InterpreterSessionScenarios.Accumulator;
        var timer = new SyntheticStageTimer { SliceMs = 0.5 };

        var first = InterpreterSessionProbes.RunAccumulatorProbe(
            host, timer, processId: 4246, sampleIndex: 0);
        var second = InterpreterSessionProbes.RunAccumulatorProbe(
            host, timer, processId: 4246, sampleIndex: 1);

        Assert.Null(first.Error);
        Assert.Null(second.Error);
        Assert.Equal("S5", first.Stage);
        Assert.Equal(scenario.ExpectedResult, first.Actual);
        Assert.Equal(scenario.ExpectedResult, second.Actual);
        Assert.StartsWith("1,2,3,", first.Actual, StringComparison.Ordinal);
        Assert.EndsWith(";counter=100", first.Actual, StringComparison.Ordinal);
        Assert.Equal(50.0, first.ElapsedMs);
        Assert.Equal(50.0, second.ElapsedMs);
        Assert.Equal(200, timer.MeasureCalls);

        var validation = InterpreterVerificationValidator.ValidateRun(
            "session-batches", [first, second], [scenario], expectedSampleCount: 2);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors));
        var report = Assert.IsType<ValidatedInterpreterRun>(validation.Report);
        Assert.Equal(2, report.Samples.Count);
    }

    [Fact]
    public void SessionShadowing_KeepsGlobalBindingAndExceptionRecoveryContinues()
    {
        var host = CreateHost();
        var timer = new SyntheticStageTimer { SliceMs = 1.5 };

        var shadow = InterpreterSessionProbes.RunShadowingProbe(
            host, timer, processId: 4247, sampleIndex: 0);

        Assert.Null(shadow.Error);
        Assert.Equal("6;value=10", shadow.Actual);
        Assert.Equal(1, timer.MeasureCalls);

        var recovery = InterpreterSessionProbes.RunExceptionRecoveryProbe(
            host, timer, processId: 4247, sampleIndex: 0);

        Assert.Null(recovery.Error);
        Assert.Equal("5;threw;12;state=12", recovery.Actual);
        Assert.Equal(4, timer.MeasureCalls);
        Assert.Equal(4.5, recovery.ElapsedMs);
        Assert.Equal(3, recovery.Operations);
        Assert.Empty(InterpreterVerificationValidator.ValidateSample(
            shadow, InterpreterSessionScenarios.Shadowing));
        Assert.Empty(InterpreterVerificationValidator.ValidateSample(
            recovery, InterpreterSessionScenarios.ExceptionRecovery));
    }

    [Fact]
    public void FailureProbes_KeepObservedActualAndValidatorRejectsValidReport()
    {
        var host = CreateHost();
        var timer = new SyntheticStageTimer { SliceMs = 1.0 };
        var mismatchScenario = new InterpreterProbeScenario(
            Name: "RealWrongResult",
            SourceCode: "result <- 6 * 7",
            ResultVariable: "result",
            ExpectedResult: "43");
        var outputScenario = new InterpreterProbeScenario(
            Name: "RealWrongOutput",
            SourceCode: "result:int <- 6 * 7\nPrintLine(result)",
            ResultVariable: "result",
            ExpectedResult: "42",
            ExpectedOutput: "43\n");

        var build = InterpreterStageProbes.RunBuildProbe(
            host, mismatchScenario, timer, processId: 5100, sampleIndex: 0);
        var first = InterpreterStageProbes.RunFirstExecutionProbe(
            host, mismatchScenario, timer, processId: 5100, sampleIndex: 0);
        var reuse = ReusedAstProbe.Create(host, mismatchScenario).RunSample(
            timer, processId: 5100, sampleIndex: 0);
        var output = InterpreterStageProbes.RunBuildProbe(
            host, outputScenario, timer, processId: 5100, sampleIndex: 0);

        foreach (var (sample, scenario) in new[]
                 {
                     (build, mismatchScenario),
                     (first, mismatchScenario),
                     (reuse, mismatchScenario),
                     (output, outputScenario)
                 })
        {
            Assert.Equal("42", sample.Actual);
            Assert.NotNull(sample.Error);
            Assert.DoesNotContain(
                InterpreterVerificationValidator.ValidateSample(sample, scenario),
                static error => error.Contains("缺少实际值", StringComparison.Ordinal));
            var validation = InterpreterVerificationValidator.ValidateRun(
                "real-failure", [sample], [scenario], expectedSampleCount: 1);
            Assert.False(validation.IsValid);
            Assert.Null(validation.Report);
            Assert.NotEmpty(validation.Errors);
        }

        Assert.Contains("结果不符", build.Error, StringComparison.Ordinal);
        Assert.Contains("结果不符", first.Error, StringComparison.Ordinal);
        Assert.Contains("结果不符", reuse.Error, StringComparison.Ordinal);
        Assert.Contains("输出不符", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidatedRun_RestrictsConstructionAndIsReadOnly()
    {
        var host = CreateHost();
        var scenario = InterpreterProbeScenarios.CreateInterpreter;
        var sample = InterpreterStageProbes.RunCreateInterpreterProbe(
            host, new SyntheticStageTimer(), processId: 5200, sampleIndex: 0);
        var input = new List<InterpreterSample> { sample };

        var validation = InterpreterVerificationValidator.ValidateRun(
            "immutable-report", input, [scenario], expectedSampleCount: 1);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors));
        var report = Assert.IsType<ValidatedInterpreterRun>(validation.Report);

        input.Clear();
        Assert.Single(report.Samples);
        Assert.Empty(typeof(ValidatedInterpreterRun).GetConstructors());
        var collection = Assert.IsAssignableFrom<ICollection<InterpreterSample>>(report.Samples);
        Assert.True(collection.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => collection.Add(sample));
    }

    [Fact]
    public void SourceIdentity_DistinguishesSourcesAndRejectsEmptyProgram()
    {
        var first = InterpreterProbeScenarios.CreateInterpreter;
        var second = new InterpreterProbeScenario(
            Name: "Other",
            SourceCode: "result <- 6 * 7 + 1",
            ResultVariable: "result",
            ExpectedResult: "43");

        Assert.NotEqual(first.SourceId, second.SourceId);
        Assert.Equal(64, first.SourceId.Length);

        var emptyScenario = new InterpreterProbeScenario(
            Name: "Empty",
            SourceCode: "   ",
            ResultVariable: "result",
            ExpectedResult: "42");
        var emptySample = new InterpreterSample(
            InterpreterSample.CurrentSchemaVersion,
            1,
            0,
            "S1",
            emptyScenario.Name,
            emptyScenario.SourceId,
            1.0,
            null,
            1,
            "42",
            "42",
            null);
        var errors = InterpreterVerificationValidator.ValidateSample(emptySample, emptyScenario);
        Assert.Contains(errors, static error => error.Contains("源码为空", StringComparison.Ordinal));
    }

    [Fact]
    public void CrossModeCatalog_AdapterKeepsExistingScenarioSourceAndExpectation()
    {
        var core = CrossModeScenarioCatalog.GetCoreScenarios();
        Assert.NotEmpty(core);
        foreach (var scenario in core)
        {
            var adapted = InterpreterProbeScenarios.FromCrossMode(scenario);
            Assert.Equal(scenario.Name, adapted.Name);
            Assert.Equal(scenario.SourceCode, adapted.SourceCode);
            Assert.False(string.IsNullOrWhiteSpace(adapted.SourceCode));
            Assert.Equal(scenario.ExpectedResult, CrossModeScenarioCatalog.ConvertToInt64(
                long.Parse(adapted.ExpectedResult, System.Globalization.CultureInfo.InvariantCulture)));
            Assert.Equal(scenario.ExpectedResult, scenario.CSharpBaseline());
        }
    }

    [Fact]
    public void Validator_RejectsInvalidSamplesAndNeverProducesValidReport()
    {
        var host = CreateHost();
        var scenario = InterpreterProbeScenarios.CreateInterpreter;
        var valid = InterpreterStageProbes.RunCreateInterpreterProbe(
            host, new SyntheticStageTimer { SliceMs = 2.0 }, processId: 5000, sampleIndex: 0);
        Assert.Empty(InterpreterVerificationValidator.ValidateSample(valid, scenario));

        var mismatch = valid with { Actual = "43" };
        var mismatchErrors = InterpreterVerificationValidator.ValidateSample(mismatch, scenario);
        Assert.Contains(mismatchErrors, static error => error.Contains("结果不符", StringComparison.Ordinal));

        var markedError = valid with { Error = "boom" };
        var errorErrors = InterpreterVerificationValidator.ValidateSample(markedError, scenario);
        Assert.Contains(errorErrors, static error => error.Contains("失败：boom", StringComparison.Ordinal));

        var wrongSource = valid with { SourceId = new string('0', 64) };
        Assert.Contains(
            InterpreterVerificationValidator.ValidateSample(wrongSource, scenario),
            static error => error.Contains("源码标识不匹配", StringComparison.Ordinal));

        var wrongStage = valid with { Stage = "S9" };
        Assert.Contains(
            InterpreterVerificationValidator.ValidateSample(wrongStage, scenario),
            static error => error.Contains("阶段无效", StringComparison.Ordinal));

        var nanElapsed = valid with { ElapsedMs = double.NaN };
        Assert.Contains(
            InterpreterVerificationValidator.ValidateSample(nanElapsed, scenario),
            static error => error.Contains("耗时无效", StringComparison.Ordinal));

        var negativeAllocation = valid with { AllocatedBytes = -1 };
        Assert.Contains(
            InterpreterVerificationValidator.ValidateSample(negativeAllocation, scenario),
            static error => error.Contains("分配量为负", StringComparison.Ordinal));

        var wrongExpected = valid with { Expected = "99", Actual = "99" };
        Assert.Contains(
            InterpreterVerificationValidator.ValidateSample(wrongExpected, scenario),
            static error => error.Contains("期望值与场景定义不符", StringComparison.Ordinal));

        var zero = InterpreterVerificationValidator.ValidateRun(
            "zero", [], [scenario], expectedSampleCount: 1);
        Assert.False(zero.IsValid);
        Assert.Null(zero.Report);
        Assert.Contains(zero.Errors, static error => error.Contains("零发现", StringComparison.Ordinal));

        var missing = InterpreterVerificationValidator.ValidateRun(
            "missing", [valid], [scenario], expectedSampleCount: 2);
        Assert.False(missing.IsValid);
        Assert.Null(missing.Report);
        Assert.Contains(missing.Errors, static error => error.Contains("样本数量不匹配", StringComparison.Ordinal));

        var duplicate = InterpreterVerificationValidator.ValidateRun(
            "duplicate", [valid, valid], [scenario], expectedSampleCount: 2);
        Assert.False(duplicate.IsValid);
        Assert.Null(duplicate.Report);
        Assert.Contains(duplicate.Errors, static error => error.Contains("样本重复", StringComparison.Ordinal));

        var missingScenario = InterpreterVerificationValidator.ValidateRun(
            "missing-scenario",
            [valid],
            [scenario, InterpreterProbeScenarios.BindingIsolation],
            expectedSampleCount: 1);
        Assert.False(missingScenario.IsValid);
        Assert.Null(missingScenario.Report);
        Assert.Contains(
            missingScenario.Errors,
            static error => error.Contains("没有样本（零发现）", StringComparison.Ordinal));

        var mixed = InterpreterVerificationValidator.ValidateRun(
            "mixed", [valid, mismatch], [scenario], expectedSampleCount: 2);
        Assert.False(mixed.IsValid);
        Assert.Null(mixed.Report);
        Assert.Contains(mixed.Errors, static error => error.Contains("结果不符", StringComparison.Ordinal));
    }

    [Fact]
    public void SampleFormat_RoundTripsNullAllocationWithoutWritingZero()
    {
        var sample = new InterpreterSample(
            InterpreterSample.CurrentSchemaVersion,
            1234,
            2,
            "S4",
            "ReuseAstLoop",
            new string('a', 64),
            0.25,
            null,
            100,
            "42",
            "42",
            null);

        var json = JsonSerializer.Serialize(sample, new JsonSerializerOptions { WriteIndented = false });
        Assert.Contains("\"AllocatedBytes\":null", json, StringComparison.Ordinal);
        Assert.Contains("\"ProcessId\":1234", json, StringComparison.Ordinal);
        Assert.Contains("\"Stage\":\"S4\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Operations\":100", json, StringComparison.Ordinal);

        var roundTrip = JsonSerializer.Deserialize<InterpreterSample>(json);
        Assert.Equal(sample, roundTrip);
        Assert.Null(roundTrip!.AllocatedBytes);
    }
}
