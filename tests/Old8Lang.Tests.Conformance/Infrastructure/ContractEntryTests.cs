namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary><see cref="Contract"/> 入口自测：默认模式、负例约束、逐级门禁与按模式登记的已知缺陷。</summary>
[Trait("Category", "Conformance")]
public class ContractEntryTests
{
    private const string Source = "x <- 1\nPrintLine(x)";
    private const string Reason = "该能力不支持字节码序列化";

    private sealed class FakeAdapter(ExecutionMode mode, Func<ExecutionMode, ModeExecutionResult> run) : IBackendAdapter
    {
        public ExecutionMode Mode => mode;
        public int Calls { get; private set; }

        public ModeExecutionResult Execute(ConformanceCase caseDef)
        {
            Calls++;
            return run(mode) with { CaseId = caseDef.CaseId, TempDirectoryPath = $"/nonexistent/{Guid.NewGuid():N}" };
        }
    }

    private static ConformanceRunner Runner(
        Func<ExecutionMode, ModeExecutionResult> run, out Dictionary<ExecutionMode, FakeAdapter> adapters)
    {
        adapters = Enum.GetValues<ExecutionMode>().ToDictionary(mode => mode, mode => new FakeAdapter(mode, run));
        return new ConformanceRunner(adapters.ToDictionary(p => p.Key, p => (IBackendAdapter)p.Value));
    }

    private static ModeExecutionResult Printed(ExecutionMode mode, string stdout) => new()
    {
        CaseId = "",
        Mode = mode,
        Status = ExecutionStatus.Succeeded,
        ActualStage = ExecutionStage.Observe,
        Stdout = stdout
    };

    private static ModeExecutionResult Raised(ExecutionMode mode, string? code, int? line) => new()
    {
        CaseId = "",
        Mode = mode,
        Status = ExecutionStatus.LanguageError,
        ActualStage = ExecutionStage.Execute,
        Diagnostic = new ObservedDiagnostic
        {
            Stage = ExecutionStage.Execute,
            ExceptionType = "TypeError",
            ErrorCode = code,
            Line = line,
            Message = "类型不匹配"
        }
    };

    private static ConformanceCase OkCase => Contract.Ok("SELF-CONTRACT-OK", "SYN-OP-001:normal", Source, "1");

    private static ConformanceCase ErrorCase =>
        Contract.Error("SELF-CONTRACT-ERROR", "SYN-OP-001:normal", Source, "TYPE_ERROR", 2);

    private static ConformanceCase OpenCase =>
        Contract.Undecided("SELF-CONTRACT-OPEN", "SYN-OP-001:normal", Source, "两种结果都有依据，应采用哪一种？", "1");

    private static KnownDefectRegistry Registry(string mode = "Vm", string fragment = "stdout 不匹配",
        string stage = "Observe", string defectId = "CMD-900") => KnownDefectRegistry.Parse($$"""
        { "conformanceEntries": [
          { "defectId": "{{defectId}}", "caseId": "SELF-CONTRACT-OK", "mode": "{{mode}}", "stage": "{{stage}}",
            "assertionId": "stdout", "failureContains": ["{{fragment}}"] },
          { "defectId": "{{defectId}}", "caseId": "SELF-CONTRACT-OK", "mode": "VmRoundTrip", "stage": "{{stage}}",
            "failureContains": ["{{fragment}}"] }
        ] }
        """);

    [Fact]
    public void Ok_RunsFourModesAndNormalizesTrailingNewline()
    {
        var report = Runner(mode => Printed(mode, "1\n"), out _).Run(OkCase);

        Assert.Equal(Enum.GetValues<ExecutionMode>(), report.ModeResults.Select(r => r.Mode));
        Assert.Equal(ConformanceOutcome.Passed, report.Outcome);
        Assert.Equal("1\n2\n", Contract.Ok("SELF", "SYN-OP-001:normal", Source, "1\r\n2").CommonExpectation.ExpectedStdout);
    }

    [Fact]
    public void ApiScenario_MapsToApiEntry()
    {
        var caseDef = Contract.Ok("SELF", "API-GLB-101:normal", Source, "1");

        Assert.Equal(["API-GLB-101"], caseDef.ApiIds);
        Assert.Empty(caseDef.FeatureIds);
        Assert.Empty(CaseValidator.Validate(caseDef, CatalogRegistry.Default));
    }

    [Theory]
    [InlineData("OTHER_ERROR", 2, "错误码不匹配")]
    [InlineData(null, 2, "错误码不匹配")]
    [InlineData("TYPE_ERROR", 1, "错误行号不匹配")]
    [InlineData("TYPE_ERROR", null, "错误行号不匹配")]
    public void Error_RejectsWrongOrMissingCodeAndLine(string? code, int? line, string reason)
    {
        var report = Runner(mode => Raised(mode, code, line), out _).Run(ErrorCase);

        Assert.Equal(ConformanceOutcome.Failed, report.Outcome);
        Assert.All(report.ModeResults, r => Assert.Contains(r.FailureReasons, f => f.Contains(reason)));
    }

    public static TheoryData<string, ConformanceCase> InvalidCases() => new()
    {
        { "错误码", Contract.Error("SELF", "SYN-OP-001:normal", Source, "", 2) },
        { "错误码", Contract.Error("SELF", "SYN-OP-001:normal", Source, "类型错误", 2) },
        { "行号", Contract.Error("SELF", "SYN-OP-001:normal", Source, "TYPE_ERROR", 0) },
        { "行号", Contract.Error("SELF", "SYN-OP-001:normal", Source, "TYPE_ERROR", 3) },
        // with 不能绕过入口规则。
        { "行号", ErrorCase with { CommonExpectation = ModeExpectation.ExpectError(ExecutionStage.Execute, "TYPE_ERROR") } },
        {
            "错误码", ErrorCase with
            {
                CommonExpectation = ModeExpectation.ExpectError(
                    ExecutionStage.Execute, exceptionTypeName: "Old8Exception", expectedLine: 2)
            }
        },
        {
            "行号", OkCase with
            {
                ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
                {
                    [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(
                        ExecutionStage.Compile, "Docs/MODE_SUPPORT.md#已知限制", "COMPILER_ERROR")
                }
            }
        },
        { "非空输出", Contract.Ok("SELF", "SYN-OP-001:normal", Source, "") },
        { "入口:维度", Contract.Ok("SELF", "SYN-OP-001", Source, "1") },
        { "入口:维度", OkCase with { ScenarioIds = [] } },
        { "入口:维度", OkCase with { ScenarioIds = ["SYN-OP-002:normal"] } },
        { "字节码往返", OkCase with { IncludeVmRoundTrip = false } },
        { "字节码往返", OkCase.WithoutRoundTrip("不支持") },
        { "缩减执行模式", OkCase with { ModesOverride = [ExecutionMode.Interpreter] } },
        { "缺陷编号", OkCase.KnownDefect("changes/Todo.md", ExecutionMode.Vm) },
        { "列出违反的模式", OkCase with { KnownDefectLink = "CMD-900" } },
        { "未执行的缺陷模式", OkCase.WithoutRoundTrip(Reason).KnownDefect("CMD-900", ExecutionMode.VmRoundTrip) },
        { "逐级门禁", OkCase.KnownDefect("CMD-900", ExecutionMode.Vm).Staged() },
        { "缺陷编号", OkCase.AwaitVm("Todo") },
        { "未登记缺陷的模式", OkCase.KnownDefect("CMD-900", ExecutionMode.Vm).AwaitVm("CMD-900") },
        { "未登记缺陷的模式", OkCase.WithoutRoundTrip(Reason).AwaitRoundTrip("CMD-900") },
        { "未登记缺陷的模式", OkCase.AwaitVm("CMD-900").Staged() },
        { "写明问题", Contract.Undecided("SELF", "SYN-OP-001:normal", Source, "？", "1") },
        { "不能同时登记缺陷", OpenCase.KnownDefect("CMD-900", ExecutionMode.Il) }
    };

    [Theory]
    [MemberData(nameof(InvalidCases))]
    public void InvalidContract_IsRejectedBeforeExecution(string expected, ConformanceCase caseDef)
    {
        var runner = Runner(mode => Printed(mode, "1\n"), out var adapters);

        var error = Assert.Throws<InvalidOperationException>(() => runner.Run(caseDef));

        Assert.Contains(expected, error.Message);
        Assert.All(adapters.Values, adapter => Assert.Equal(0, adapter.Calls));
    }

    [Fact]
    public void WithoutRoundTrip_SkipsOnlyRoundTrip()
    {
        var report = Runner(mode => Printed(mode, "1\n"), out _).Run(OkCase.WithoutRoundTrip(Reason));

        Assert.Equal([ExecutionMode.Interpreter, ExecutionMode.Il, ExecutionMode.Vm], report.ModeResults.Select(r => r.Mode));
        Assert.Equal(ConformanceOutcome.Passed, report.Outcome);
    }

    [Fact]
    public void StageIn_KeepsCodeAndLineAndCoversRoundTrip()
    {
        var caseDef = ErrorCase.StageIn(ExecutionMode.Vm, ExecutionStage.Compile, "Docs/MODE_SUPPORT.md#已知限制");

        var roundTrip = caseDef.GetExpectationFor(ExecutionMode.VmRoundTrip).Error;

        Assert.Equal(caseDef.CommonExpectation.Error! with { ExpectedStage = ExecutionStage.Compile }, roundTrip);
        Assert.Equal(ExecutionStage.Execute, caseDef.GetExpectationFor(ExecutionMode.Il).Error!.ExpectedStage);
        Assert.Throws<InvalidOperationException>(() => OkCase.StageIn(ExecutionMode.Il, ExecutionStage.Compile, "x"));
    }

    [Theory]
    [InlineData(ExecutionMode.Interpreter, 1)]
    [InlineData(ExecutionMode.Il, 2)]
    [InlineData(ExecutionMode.Vm, 3)]
    public void Staged_BlocksLaterModesAndStillFailsThroughHarness(ExecutionMode failing, int executed)
    {
        var runner = Runner(mode => Printed(mode, mode == failing ? "2\n" : "1\n"), out var adapters);

        var report = runner.Run(OkCase.Staged());

        Assert.Equal(executed, adapters.Values.Sum(a => a.Calls));
        Assert.Equal(4 - executed, report.ModeResults.Count(r => r.Execution.Status == ExecutionStatus.Blocked));
        // 后置检查不得把“被阻断”误报成工作区缺失，掩盖真正的失败原因。
        ConformanceHarness.VerifyPostconditions(report);
        var failure = Assert.Throws<Xunit.Sdk.FailException>(() => ConformanceAssert.Pass(report));
        Assert.Contains("stdout 不匹配", failure.Message);
        Assert.Contains("后续模式已阻断", failure.Message);
    }

    [Fact]
    public void KnownDefect_AcceptsOnlyRegisteredFailureInListedModes()
    {
        var caseDef = OkCase.KnownDefect("CMD-900", ExecutionMode.Vm);
        var report = Runner(mode => Printed(mode, caseDef.IsKnownDefectIn(mode) ? "2\n" : "1\n"), out _).Run(caseDef);

        Assert.Equal(ConformanceOutcome.KnownFailure, report.Outcome);
        Assert.Empty(Registry().Validate(report));
        Assert.Equal([null, null, "CMD-900", "CMD-900"], Enum.GetValues<ExecutionMode>().Select(caseDef.DefectLinkFor));

        foreach (var (registry, expected) in new[]
                 {
                     (KnownDefectRegistry.Parse("""{ "conformanceEntries": [] }"""), "未登记"),
                     (Registry(defectId: "CMD-901"), "未登记"),
                     (Registry(mode: "Il"), "未登记"),
                     (Registry(fragment: "错误码不匹配"), "登记不一致"),
                     (Registry(fragment: " "), "登记不一致"),
                     (Registry(stage: "Execute"), "登记不一致")
                 })
        {
            var failure = Assert.Throws<Xunit.Sdk.FailException>(() => ConformanceAssert.Pass(report, registry));
            Assert.Contains(expected, failure.Message);
        }
    }

    [Fact]
    public void KnownDefect_FailsWhenRecoveredOrWhenAnotherModeFails()
    {
        var caseDef = OkCase.KnownDefect("CMD-900", ExecutionMode.Vm);

        var recovered = Runner(mode => Printed(mode, "1\n"), out _).Run(caseDef);
        Assert.Equal(ConformanceOutcome.KnownDefectRecovered, recovered.Outcome);
        var failure = Assert.Throws<Xunit.Sdk.FailException>(() => ConformanceAssert.Pass(recovered, Registry()));
        Assert.Contains("缺陷已修复", failure.Message);

        // 只有直接执行仍失败、往返已通过，同样要求更新登记。
        var partial = Runner(mode => Printed(mode, mode == ExecutionMode.Vm ? "2\n" : "1\n"), out _).Run(caseDef);
        Assert.Equal(ConformanceOutcome.KnownDefectRecovered, partial.Outcome);

        var spread = Runner(mode => Printed(mode, mode == ExecutionMode.Interpreter ? "1\n" : "2\n"), out _).Run(caseDef);
        Assert.Equal(ConformanceOutcome.Failed, spread.Outcome);
        Assert.Throws<Xunit.Sdk.FailException>(() => ConformanceAssert.Pass(spread, Registry()));
    }

    [Fact]
    public void KnownDefect_SupportsDifferentDefectsPerMode()
    {
        var caseDef = OkCase.KnownDefect("CMD-900", ExecutionMode.Il).KnownDefect("CMD-901", ExecutionMode.Vm);

        Assert.Equal([null, "CMD-900", "CMD-901", "CMD-901"], Enum.GetValues<ExecutionMode>().Select(caseDef.DefectLinkFor));

        var report = Runner(mode => Printed(mode, mode == ExecutionMode.Interpreter ? "1\n" : "2\n"), out _).Run(caseDef);
        Assert.Equal(ConformanceOutcome.KnownFailure, report.Outcome);
        // VM 登记为 CMD-901，IL 没有登记。
        var problem = Assert.Single(Registry(defectId: "CMD-901").Validate(report));
        Assert.Contains("CMD-900", problem);
    }

    [Theory]
    [InlineData("1\n")]
    [InlineData("2\n")]
    public void AwaitVm_NeitherPassesNorHidesOtherModes(string vmOutput)
    {
        var caseDef = OkCase.AwaitVm("CMD-900");

        // 等待中的模式无论结果如何，用例都不算通过。
        var waiting = Runner(mode => Printed(mode, caseDef.IsAwaitingIn(mode) ? vmOutput : "1\n"), out var adapters).Run(caseDef);
        Assert.Equal(ConformanceOutcome.AwaitingBaseline, waiting.Outcome);
        Assert.All(adapters.Values, adapter => Assert.Equal(1, adapter.Calls));
        ConformanceAssert.Pass(waiting, Registry());

        var broken = Runner(mode => Printed(mode, mode == ExecutionMode.Il ? "2\n" : "1\n"), out _).Run(caseDef);
        Assert.Equal(ConformanceOutcome.Failed, broken.Outcome);

        // 只等待往返时，VM 直接执行仍须通过。
        var roundTripOnly = Runner(mode => Printed(mode, mode == ExecutionMode.Vm ? "2\n" : "1\n"), out _)
            .Run(OkCase.AwaitRoundTrip("CMD-900"));
        Assert.Equal(ConformanceOutcome.Failed, roundTripOnly.Outcome);
    }

    [Fact]
    public void Undecided_RecordsCurrentOutputAndFailsWhenItChanges()
    {
        var caseDef = OpenCase.ObservedIn(ExecutionMode.Il, ModeExpectation.Success("2\n"));

        var same = Runner(mode => Printed(mode, mode == ExecutionMode.Il ? "2\n" : "1\n"), out _).Run(caseDef);
        Assert.Equal(ConformanceOutcome.Undecided, same.Outcome);
        ConformanceAssert.Pass(same, Registry());

        // 即使 IL 变得与其他模式一致，现状也已改变，须重新确认。
        var changed = Runner(mode => Printed(mode, "1\n"), out _).Run(caseDef);
        Assert.Equal(ConformanceOutcome.Failed, changed.Outcome);
        Assert.Throws<InvalidOperationException>(() => OkCase.ObservedIn(ExecutionMode.Il, ModeExpectation.Success("2\n")));
    }
}
