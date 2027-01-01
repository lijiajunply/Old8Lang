using Old8Lang.Bytecode.VM;
using Old8Lang.Bytecode.VM.Diagnostics;
using Old8Lang.Hosting;
using Old8Lang.Semantic;
using Old8Lang.Tests.Backends.VirtualMachine.Optimization;

namespace Old8Lang.Tests.Backends.VirtualMachine.Diagnostics;

/// <summary>
/// VM 纯规则对照真实字节码元数据与分层编译策略：只报告异步函数、生成器这两类
/// 明确被 CanCompileFunction 排除的结构；普通函数（含带异常表而无法编译的函数）不发提示，
/// 禁用 JIT 或使用不同策略也不改变提示文本与语义。
/// </summary>
public class VmPerformanceHintRuleTests
{
    private const string Uri = "file:///memory/perf-vm.old8";
    private const string FileName = "perf-vm.old8";

    private static StaticSemanticResult Analyze(string source, TypeCheckLevel level = TypeCheckLevel.Checked) =>
        StaticSemanticAnalysis.AnalyzeText(
            source,
            uri: Uri,
            filePath: FileName,
            level: level,
            mode: SemanticTargetMode.Vm,
            projectRoot: Path.Combine(Path.GetTempPath(), "old8-perf-vm"));

    private static IReadOnlyList<PerformanceHint> Evaluate(StaticSemanticResult analysis) =>
        new VmPerformanceHintRule().Evaluate(new PerformanceHintContext(PerformanceDiagnosticTarget.Vm, analysis));

    private static int LineOf(string source, string marker)
    {
        var lines = source.ReplaceLineEndings("\n").Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            if (lines[index].Contains(marker, StringComparison.Ordinal)) return index + 1;
        }

        throw new InvalidOperationException($"fixture 缺少标记 {marker}");
    }

    [Fact]
    public void Rule_ReportsOnlyAsyncAndGenerator_AndMergesAsyncGenerator()
    {
        const string source = """
            func add(a:int, b:int):int { return a + b }
            async func load():int { return 1 }
            func counters():int {
                yield 1
            }
            async func stream():int {
                yield 1
            }
            func guarded(x:int):int {
                try { return x } catch e { return 0 }
            }
            """;
        var analysis = Analyze(source);
        Assert.False(analysis.HasErrors);
        var facts = Assert.IsAssignableFrom<IReadOnlyList<StaticFunctionAnalysisFact>>(analysis.FunctionFacts);
        Assert.Equal(5, facts.Count);

        var hints = Evaluate(analysis);
        Assert.Equal(3, hints.Count);
        var asyncHint = Assert.Single(hints, hint => hint.Range.Line == LineOf(source, "async func load"));
        Assert.Equal(PerformanceDiagnosticTarget.Vm, asyncHint.Target);
        Assert.Equal(PerformanceReasonIds.VmAsyncUnsupported, asyncHint.ReasonId);
        Assert.Equal(PerformanceHintEvidenceKind.BackendRule, asyncHint.EvidenceKind);
        Assert.Equal("function", asyncHint.NodeKind);
        Assert.Equal("当前 VM 不编译此异步函数", asyncHint.Detail);
        Assert.Contains("异步行为仍然有效", asyncHint.Advice, StringComparison.Ordinal);

        var generatorHint = Assert.Single(hints, hint => hint.Range.Line == LineOf(source, "func counters"));
        Assert.Equal(PerformanceReasonIds.VmGeneratorUnsupported, generatorHint.ReasonId);
        Assert.Equal(PerformanceHintEvidenceKind.BackendRule, generatorHint.EvidenceKind);
        Assert.Equal("当前 VM 不编译此生成器", generatorHint.Detail);
        Assert.Contains("生成器行为仍然有效", generatorHint.Advice, StringComparison.Ordinal);

        var mergedHint = Assert.Single(hints, hint => hint.Range.Line == LineOf(source, "async func stream"));
        Assert.Equal(PerformanceReasonIds.VmGeneratorUnsupported, mergedHint.ReasonId);
        Assert.Equal(PerformanceHintEvidenceKind.BackendRule, mergedHint.EvidenceKind);
        Assert.Contains("异步函数", mergedHint.Detail, StringComparison.Ordinal);
        Assert.Contains("生成器", mergedHint.Detail, StringComparison.Ordinal);
        Assert.Contains("VM01", mergedHint.Detail, StringComparison.Ordinal);
        Assert.Contains("VM02", mergedHint.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(hints, hint => hint.Range.Line == LineOf(source, "func add"));
        Assert.DoesNotContain(hints, hint => hint.Range.Line == LineOf(source, "func guarded"));
        Assert.All(hints, hint =>
        {
            Assert.DoesNotContain("已编译", hint.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain("已晋级", hint.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain("一定", hint.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain("直接调用", hint.Detail, StringComparison.Ordinal);
        });

        var counters = Assert.Single(facts, fact => fact.Name == "counters");
        Assert.False(counters.IsAsync);
        Assert.True(counters.IsGenerator);
        var stream = Assert.Single(facts, fact => fact.Name == "stream");
        Assert.True(stream.IsAsync);
        Assert.True(stream.IsGenerator);
        var guarded = Assert.Single(facts, fact => fact.Name == "guarded");
        Assert.False(guarded.IsAsync);
        Assert.False(guarded.IsGenerator);
    }

    [Fact]
    public void Rule_MatchesRealBytecodeMetadata_AndPolicyDecisionsNeverCompileRestrictedFunctions()
    {
        const string source = """
            func addOne(x:int):int { return x + 1 }
            async func fetch(x:int):int { return x + 2 }
            func seq(n:int) {
                i <- 0
                while i < n {
                    yield i
                    i <- i + 1
                }
            }
            async func stream(n:int) {
                i <- 0
                while i < n {
                    yield i
                    i <- i + 1
                }
            }
            func guarded(x:int):int {
                try { return x } catch e { return 0 }
            }
            result <- addOne(1)
            for v in seq(3) { result <- result + v }
            result <- result + await fetch(2)
            async for v in stream(3) { result <- result + v }
            result <- result + guarded(5)
            """;
        var analysis = Analyze(source);
        Assert.False(analysis.HasErrors);
        var hints = Evaluate(analysis);
        var factByLine = analysis.FunctionFacts!.ToDictionary(fact => fact.Line);
        var compiledFile = VmTieringHarness.Compile(source);
        foreach (var fact in analysis.FunctionFacts!)
        {
            var metadata = compiledFile.Function(fact.Name);
            Assert.Equal(metadata.IsAsync, fact.IsAsync);
            Assert.Equal(metadata.IsGenerator, fact.IsGenerator);
            var expectedHint = metadata.IsAsync || metadata.IsGenerator;
            Assert.Equal(expectedHint, hints.Any(hint => hint.Range.Line == fact.Line));
            if (!expectedHint) continue;
            var hint = Assert.Single(hints, item => item.Range.Line == fact.Line);
            Assert.Equal(metadata.IsGenerator
                ? PerformanceReasonIds.VmGeneratorUnsupported
                : PerformanceReasonIds.VmAsyncUnsupported, hint.ReasonId);
            Assert.Equal(fact.SymbolIdentity, hint.SubjectId);
            Assert.Equal(fact.Column, hint.Range.Column);
        }

        Assert.True(compiledFile.Function("guarded").ExceptionTable.Count > 0);
        Assert.DoesNotContain(hints, hint => hint.Range.Line == factByLine.Values.Single(f => f.Name == "guarded").Line);

        // Off：完全不编译，但结果一致。
        var offVm = VmTieringHarness.Start(VmTieringHarness.RoundTrip(VmTieringHarness.Compile(source)), VmJitPolicy.Off);
        Assert.Equal(17, offVm.GetGlobalVariable("result"));
        Assert.Equal(0, offVm.GetJitSnapshot().CompileSuccesses);
        Assert.Equal(0, offVm.GetJitSnapshot().DelegateExecutions);

        // Eager：只有普通无异常表的 addOne 编译并执行委托；异步/生成器/带异常表函数不产生委托执行。
        var eagerVm = VmTieringHarness.Start(VmTieringHarness.RoundTrip(VmTieringHarness.Compile(source)), VmJitPolicy.Eager);
        Assert.Equal(17, eagerVm.GetGlobalVariable("result"));
        var eagerSnapshot = eagerVm.GetJitSnapshot();
        Assert.Equal(1, eagerSnapshot.CompileSuccesses);
        Assert.Equal(1, eagerSnapshot.DelegateExecutions);

        // Adaptive：未受限且可编译的函数晋级，受限结构保持拒绝，不能据静态提示声称已晋级。
        var adaptiveVm = VmTieringHarness.Start(
            VmTieringHarness.RoundTrip(VmTieringHarness.Compile(source)),
            VmTieringHarness.Adaptive(1));
        Assert.Equal(17, adaptiveVm.GetGlobalVariable("result"));
        var adaptiveSnapshot = adaptiveVm.GetJitSnapshot();
        Assert.Equal(1, adaptiveSnapshot.CompileSuccesses);
        Assert.Equal(1, adaptiveSnapshot.DelegateExecutions);
        Assert.Equal(FunctionTier.Tier1, adaptiveSnapshot.Find("addOne")?.Tier);
        string[] restricted = ["fetch", "seq", "stream", "guarded"];
        Assert.DoesNotContain(hints, hint => hint.Range.Line == factByLine.Values.Single(f => f.Name == "addOne").Line);
        Assert.All(adaptiveSnapshot.Functions.Where(item => restricted.Contains(item.Name)), item =>
        {
            Assert.NotEqual(FunctionTier.Tier1, item.Tier);
            Assert.NotEqual(FunctionTier.Tier2, item.Tier);
        });
    }

    [Fact]
    public void Collector_ComposesVmRule_StableAcrossOrderAndCacheReuse()
    {
        var source = """
            async func load():int { return 1 }
            func counters():int { yield 1 }
            """.ReplaceLineEndings("\r\n");
        var firstPath = Path.Combine(Path.GetTempPath(), "old8-perf-vm", "中文目录", "客户.old8");
        var secondPath = Path.Combine(Path.GetTempPath(), "old8-perf-vm", "中文目录", "订单.old8");
        var cache = new StaticSemanticAnalysisCache();
        var first = StaticSemanticAnalysis.AnalyzeText(source, uri: TypeCheckConfig.ToFileUri(firstPath),
            filePath: firstPath, level: TypeCheckLevel.Checked, mode: SemanticTargetMode.Vm, cache: cache);
        var firstReuse = StaticSemanticAnalysis.AnalyzeText(source, uri: TypeCheckConfig.ToFileUri(firstPath),
            filePath: firstPath, level: TypeCheckLevel.Checked, mode: SemanticTargetMode.Vm, cache: cache);
        var second = StaticSemanticAnalysis.AnalyzeText(source, uri: TypeCheckConfig.ToFileUri(secondPath),
            filePath: secondPath, level: TypeCheckLevel.Checked, mode: SemanticTargetMode.Vm, cache: cache);
        Assert.Equal(first.FunctionFacts, firstReuse.FunctionFacts);

        var rules = PerformanceDiagnosticsComposition.CreateRules(PerformanceDiagnosticTarget.Vm);
        Assert.Contains(rules, rule => rule is VmPerformanceHintRule);
        var forward = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Vm, [first, second, firstReuse], true, rules));
        var reversed = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Vm, [second, firstReuse, first], true, rules));

        Assert.Equal(Project(forward), Project(reversed));
        Assert.True(forward.IsComplete);
        Assert.Equal(4, forward.Hints.Count);
        Assert.Equal(2, forward.Hints.Count(hint => hint.ReasonId == PerformanceReasonIds.VmAsyncUnsupported));
        Assert.Equal(2, forward.Hints.Count(hint => hint.ReasonId == PerformanceReasonIds.VmGeneratorUnsupported));
        Assert.Equal(2, forward.Coverage.Count);
        Assert.All(forward.Coverage, scope =>
        {
            Assert.Equal(PerformanceCoverageStatus.Complete, scope.Status);
            Assert.True(scope.RulesApplied);
        });
    }

    [Fact]
    public void Collector_MissingFunctionFactsOrOldSummary_DegradesToU01NotZero()
    {
        const string source = "async func load():int { return 1 }";
        var baseline = Analyze(source);
        var missingFacts = baseline with { FunctionFacts = null };
        var missingSnapshot = baseline with { Snapshot = null };
        Assert.Empty(new VmPerformanceHintRule().Evaluate(
            new PerformanceHintContext(PerformanceDiagnosticTarget.Il, baseline)));

        var factsReport = PerformanceDiagnosticsComposition.Collect(PerformanceDiagnosticTarget.Vm, [missingFacts]);
        Assert.True(factsReport.HasUnknowns);
        var factsHint = Assert.Single(factsReport.Hints);
        Assert.Equal(PerformanceReasonIds.Insufficient, factsHint.ReasonId);
        Assert.Equal(PerformanceHintEvidenceKind.Unknown, factsHint.EvidenceKind);
        Assert.Equal("file", factsHint.NodeKind);
        Assert.False(factsReport.IsComplete);
        var factsScope = Assert.Single(factsReport.Coverage);
        Assert.True(factsScope.RulesApplied);
        Assert.Equal(PerformanceCoverageStatus.Limited, factsScope.Status);
        Assert.Contains("缺少函数结构事实", factsScope.Detail, StringComparison.Ordinal);

        var snapshotReport = PerformanceDiagnosticsComposition.Collect(PerformanceDiagnosticTarget.Vm, [missingSnapshot]);
        Assert.False(snapshotReport.IsComplete);
        Assert.True(snapshotReport.HasUnknowns);
        var snapshotHint = Assert.Single(snapshotReport.Hints);
        Assert.Equal(PerformanceReasonIds.Insufficient, snapshotHint.ReasonId);
        Assert.Equal(PerformanceHintEvidenceKind.Unknown, snapshotHint.EvidenceKind);
        Assert.Equal("file", snapshotHint.NodeKind);
        var snapshotScope = Assert.Single(snapshotReport.Coverage);
        Assert.Equal(PerformanceCoverageStatus.Limited, snapshotScope.Status);
        Assert.False(snapshotScope.RulesApplied);

        var missingFactsHint = Assert.Single(Evaluate(missingFacts));
        Assert.Contains("缺少函数结构事实", missingFactsHint.Detail, StringComparison.Ordinal);
        var missingSnapshotHint = Assert.Single(Evaluate(missingSnapshot));
        Assert.Contains("缺少完整语义快照", missingSnapshotHint.Detail, StringComparison.Ordinal);

        var zero = PerformanceDiagnosticsComposition.Collect(PerformanceDiagnosticTarget.Vm, [Analyze("func add():int { return 1 }")]);
        Assert.Empty(zero.Hints);
        Assert.True(zero.IsComplete);
        Assert.False(zero.HasUnknowns);
    }

    [Fact]
    public void Rule_ResultPreludeHelpers_DoNotLeakHintsOrFacts()
    {
        (string Source, string ExpectedName)[] cases =
        [
            ("func run(action) { return CaptureAsync(action) }", "run"),
            ("func make(x:int):Result<int, string> { return Result<int, string>.Ok(x) }", "make")
        ];

        foreach (var (source, expectedName) in cases)
        {
            var analysis = Analyze(source);
            Assert.False(analysis.HasErrors);
            var fact = Assert.Single(analysis.FunctionFacts!);
            Assert.Equal(expectedName, fact.Name);
            Assert.False(fact.IsAsync);
            Assert.False(fact.IsGenerator);
            Assert.Empty(Evaluate(analysis));
            var report = PerformanceDiagnosticsComposition.Collect(PerformanceDiagnosticTarget.Vm, [analysis]);
            Assert.Empty(report.Hints);
            Assert.True(report.IsComplete);
            Assert.DoesNotContain(report.Hints, hint => hint.Detail.Contains("CaptureAsync", StringComparison.Ordinal) ||
                                                         hint.Detail.Contains("不编译此异步函数", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Collector_SourceErrors_SkipsVmRulesAndPreservesDiagnostics()
    {
        const string source = "async func load():int { return \"oops\" }";
        var result = Analyze(source, TypeCheckLevel.Strict);
        Assert.True(result.HasErrors);
        var originalDiagnostics = result.Diagnostics.ToList();
        Assert.Empty(Evaluate(result));
        var report = PerformanceDiagnosticsComposition.Collect(PerformanceDiagnosticTarget.Vm, [result]);
        Assert.Empty(report.Hints);
        Assert.False(report.IsComplete);
        var scope = Assert.Single(report.Coverage);
        Assert.Equal(PerformanceCoverageStatus.NotAnalyzed, scope.Status);
        Assert.False(scope.RulesApplied);
        Assert.Contains("源码存在错误", scope.Detail, StringComparison.Ordinal);
        Assert.Equal(originalDiagnostics, result.Diagnostics);
    }

    private static string Project(PerformanceDiagnosticReport report) =>
        string.Join(
            "\n",
            report.Hints.Select(hint =>
                    $"{hint.Target}|{hint.Uri}|{hint.Range.Line}:{hint.Range.Column}-{hint.Range.EndLine}:{hint.Range.EndColumn}|{hint.SubjectId}|{hint.ReasonId}|{hint.EvidenceKind}|{hint.Detail}|{hint.Advice}")
                .Concat(report.Coverage.Select(scope =>
                    $"scope|{scope.Uri}|{scope.Status}|{scope.Detail}|{scope.RulesApplied}")));
}
