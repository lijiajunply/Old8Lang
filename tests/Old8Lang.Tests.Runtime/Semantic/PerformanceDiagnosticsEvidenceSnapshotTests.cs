using Old8Lang.Semantic;

namespace Old8Lang.Tests.Runtime.Semantic;

/// <summary>
/// P0 证据基线：固定 dynamic / checked / strict 三种级别下同一源码的 Evidence、Calls、
/// 诊断差异与函数结构事实，避免后续规则改动悄悄改变静态证据口径。
/// </summary>
public class PerformanceDiagnosticsEvidenceSnapshotTests
{
    private const string EvidenceSource = """
        class Item {
            public func describe():string { return "item" }
        }
        func pick(x:int):int { return x }
        func pick(x:string):string { return x }
        func bad():int { return "text" }
        func use(item) {
            a <- item.describe()
            b <- pick(item)
            return b
        }
        """;

    private static StaticSemanticResult Analyze(string source, TypeCheckLevel level) =>
        StaticSemanticAnalysis.AnalyzeText(
            source,
            uri: "file:///memory/perf-levels.old8",
            filePath: "perf-levels.old8",
            level: level,
            mode: SemanticTargetMode.Il);

    private static string NormalizeEvidence(StaticSemanticResult result) =>
        string.Join("\n", result.Evidence.Select(item =>
            $"{item.Kind}|{item.Name}|{item.Line}:{item.Column}-{item.EndLine}:{item.EndColumn}|{item.TypeName}|{item.EvidenceKind}|{item.UnknownReason}|{item.Reason}|{item.SymbolIdentity}|{item.DeclarationIdentity}|{string.Join(",", item.CandidateDetails?.Select(c => $"{c.Name}:{c.Status}:{c.Selected}") ?? [])}"));

    private static string NormalizeCalls(StaticSemanticResult result) =>
        string.Join("\n", result.Calls.Select(item =>
            $"{item.Name}|{item.ReturnType}|{item.ParameterCount}|{item.Selected}|{item.Status}|{item.Reason}|{item.ParameterSignature}"));

    private static string NormalizeDiagnostics(StaticSemanticResult result) =>
        string.Join("\n", result.Diagnostics.Select(item =>
            $"{item.Code}|{item.Severity}|{item.Line}:{item.Column}|{item.Message}"));

    [Fact]
    public void EvidenceSnapshot_DynamicCheckedStrict_RecordActualEvidenceCallsAndDiagnosticsDifferences()
    {
        var dynamic = Analyze(EvidenceSource, TypeCheckLevel.Dynamic);
        var checkedResult = Analyze(EvidenceSource, TypeCheckLevel.Checked);
        var strict = Analyze(EvidenceSource, TypeCheckLevel.Strict);

        Assert.True(dynamic.Snapshot?.Project.TypeInference.Enabled);
        Assert.True(checkedResult.Snapshot?.Project.TypeInference.Enabled);
        Assert.True(strict.Snapshot?.Project.TypeInference.Enabled);

        // Evidence 在三个级别完全相同：级别差异只落在诊断报告策略上，不切换 strict 也不关闭推断。
        Assert.Equal(NormalizeEvidence(dynamic), NormalizeEvidence(checkedResult));
        Assert.Equal(NormalizeEvidence(dynamic), NormalizeEvidence(strict));
        Assert.Equal(NormalizeCalls(dynamic), NormalizeCalls(checkedResult));
        Assert.Equal(NormalizeCalls(dynamic), NormalizeCalls(strict));

        Assert.Contains(dynamic.Evidence, item =>
            item.Kind == "call" && item.Name == "item.describe" &&
            item.EvidenceKind == TypeEvidenceKind.Unknown &&
            item.UnknownReason == SemanticUnknownReason.TargetTypeUnknown);
        Assert.Contains(dynamic.Evidence, item =>
            item.Kind == "call" && item.Name == "pick" &&
            item.EvidenceKind == TypeEvidenceKind.Unknown &&
            item.UnknownReason == SemanticUnknownReason.AmbiguousBinding &&
            item.CandidateDetails?.Count == 2);
        var badIdentifier = Assert.Single(dynamic.Evidence, item => item.Kind == "identifier" && item.Name == "item" &&
            item.Line == 8 && item.UnknownReason == SemanticUnknownReason.MissingTypeAnnotation);
        Assert.False(string.IsNullOrWhiteSpace(badIdentifier.SymbolIdentity));
        var ambiguousCandidates = dynamic.Calls.Where(item => item.Name == "pick" && item.Status == "Ambiguous").ToList();
        Assert.Equal(2, ambiguousCandidates.Count);
        Assert.All(ambiguousCandidates, candidate => Assert.False(candidate.Selected));

        // 诊断表现：dynamic 不报告证明类警告；checked 为警告且不算错误；strict 升级为错误。
        Assert.Empty(dynamic.Diagnostics);
        Assert.False(dynamic.HasErrors);
        var checkedCodes = checkedResult.Diagnostics.Select(item => (item.Code, item.Severity)).OrderBy(item => item.Code, StringComparer.Ordinal).ToArray();
        Assert.Equal(
            [
                (StaticDiagnosticCodes.TypeMismatch, StaticSemanticDiagnosticSeverity.Warning),
                (StaticDiagnosticCodes.AmbiguousCall, StaticSemanticDiagnosticSeverity.Warning)
            ],
            checkedCodes);
        Assert.False(checkedResult.HasErrors);
        var strictCodes = strict.Diagnostics.Select(item => (item.Code, item.Severity)).OrderBy(item => item.Code, StringComparer.Ordinal).ToArray();
        Assert.Equal(
            [
                (StaticDiagnosticCodes.TypeMismatch, StaticSemanticDiagnosticSeverity.Error),
                (StaticDiagnosticCodes.AmbiguousCall, StaticSemanticDiagnosticSeverity.Error)
            ],
            strictCodes);
        Assert.True(strict.HasErrors);
        Assert.Equal(checkedResult.Diagnostics.Select(item => item.Code), strict.Diagnostics.Select(item => item.Code));
    }

    [Fact]
    public void EvidenceSnapshot_CheckedAndStrictRules_OnlyStrictSkipsCollector()
    {
        var checkedResult = Analyze(EvidenceSource, TypeCheckLevel.Checked);
        var strict = Analyze(EvidenceSource, TypeCheckLevel.Strict);
        var rule = new CountingRule();
        var rules = new IPerformanceHintRule[] { rule };

        var checkedReport = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il, [checkedResult], true, rules));
        var strictReport = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il, [strict], true, rules));

        Assert.Equal(1, rule.Calls);
        Assert.True(checkedReport.IsComplete);
        Assert.Equal(2, checkedReport.Hints.Count);
        Assert.Equal(
            [PerformanceReasonIds.IlReceiverTypeUnknown, PerformanceReasonIds.Insufficient],
            checkedReport.Hints.Select(hint => hint.ReasonId));
        Assert.False(strictReport.IsComplete);
        Assert.Empty(strictReport.Hints);
        var scope = Assert.Single(strictReport.Coverage);
        Assert.Equal(PerformanceCoverageStatus.NotAnalyzed, scope.Status);
        Assert.False(scope.RulesApplied);
        Assert.Contains("源码存在错误", scope.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void FunctionFacts_RecordSyntaxOnlyAsyncGeneratorAndOwnerFacts()
    {
        const string source = """
            func plain(x:int):int { return x }
            async func fetch(x:int):int { return x }
            func numbers() {
                try {
                    yield 1
                } catch e {
                    yield 2
                }
            }
            async func stream() { yield 1 }
            class Service {
                public async func load():int { return 1 }
                public func values() { yield 1 }
            }
            func nestedHost() {
                func nested() { yield 1 }
                return 1
            }
            """;
        var result = Analyze(source, TypeCheckLevel.Checked);
        Assert.False(result.HasErrors);
        var facts = Assert.IsAssignableFrom<IReadOnlyList<StaticFunctionAnalysisFact>>(result.FunctionFacts);
        var byName = facts.GroupBy(fact => fact.Name).ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        Assert.True(facts.Count == 8, $"实际名称与数量：{string.Join(",", facts.Select(f => $"{f.Name}@{f.Line}:{f.Owner}"))}");
        Assert.False(Assert.Single(byName["plain"]).IsAsync);
        Assert.False(Assert.Single(byName["plain"]).IsGenerator);
        Assert.True(Assert.Single(byName["fetch"]).IsAsync);
        var numbers = Assert.Single(byName["numbers"]);
        Assert.False(numbers.IsAsync);
        Assert.True(numbers.IsGenerator);
        var stream = Assert.Single(byName["stream"]);
        Assert.True(stream.IsAsync);
        Assert.True(stream.IsGenerator);
        var load = Assert.Single(byName["load"]);
        Assert.True(load.IsAsync);
        Assert.False(load.IsGenerator);
        Assert.Equal("Service", load.Owner);
        var values = Assert.Single(byName["values"]);
        Assert.True(values.IsGenerator);
        Assert.Equal("Service", values.Owner);
        Assert.True(Assert.Single(byName["nested"]).IsGenerator);
        Assert.False(Assert.Single(byName["nestedHost"]).IsGenerator);

        Assert.All(facts, fact =>
        {
            Assert.Equal("file:///memory/perf-levels.old8", fact.Uri);
            Assert.True(fact.Line >= 1);
            Assert.True(fact.Column >= 0);
            Assert.True(fact.EndColumn > fact.Column);
            Assert.False(string.IsNullOrWhiteSpace(fact.SymbolIdentity));
        });
        var fetch = Assert.Single(byName["fetch"]);
        Assert.Equal(2, fetch.Line);
        Assert.Equal(0, fetch.Column);
        Assert.Equal(5, fetch.EndColumn);

        var empty = Analyze("value <- 1", TypeCheckLevel.Checked);
        Assert.NotNull(empty.FunctionFacts);
        Assert.Empty(empty.FunctionFacts!);
    }

    [Fact]
    public void FunctionFacts_ExcludesResultPreludeInjectedHelpers()
    {
        (string Source, string ExpectedName)[] cases =
        [
            ("func run(action) { return CaptureAsync(action) }", "run"),
            ("func make(x:int):Result<int, string> { return Result<int, string>.Ok(x) }", "make")
        ];

        foreach (var (source, expectedName) in cases)
        {
            var result = Analyze(source, TypeCheckLevel.Checked);
            Assert.False(result.HasErrors);
            var facts = Assert.IsAssignableFrom<IReadOnlyList<StaticFunctionAnalysisFact>>(result.FunctionFacts);
            var fact = Assert.Single(facts);
            Assert.Equal(expectedName, fact.Name);
            Assert.False(fact.IsAsync);
            Assert.False(fact.IsGenerator);
            Assert.Equal("file:///memory/perf-levels.old8", fact.Uri);
            Assert.InRange(fact.Line, 1, source.Split('\n').Length);
            Assert.DoesNotContain(facts, item => item.Name is "CaptureAsync" or "IsSuccess" or "IsFailure" or "Map" or "FlatMap");
        }
    }

    [Fact]
    public void FunctionFacts_OldSummaryMissingField_IsNullAndDistinctFromEmpty()
    {
        var result = Analyze("func add(a:int, b:int):int { return a + b }", TypeCheckLevel.Checked);
        Assert.Single(result.FunctionFacts!);
        var oldSummary = result with { FunctionFacts = null };
        Assert.Null(oldSummary.FunctionFacts);
        Assert.Same(result.Diagnostics, oldSummary.Diagnostics);
        Assert.Same(result.Evidence, oldSummary.Evidence);
    }

    private sealed class CountingRule : IPerformanceHintRule
    {
        public string Id => "counting";

        public int Calls { get; private set; }

        public IReadOnlyList<PerformanceHint> Evaluate(PerformanceHintContext context)
        {
            Calls++;
            var analysis = context.Analysis;
            var receiver = analysis.Evidence.Single(item => item.Kind == "call" && item.Name == "item.describe");
            var ambiguous = analysis.Evidence.Single(item => item.Kind == "call" && item.Name == "pick" &&
                                                              item.UnknownReason == SemanticUnknownReason.AmbiguousBinding);
            return
            [
                new PerformanceHint(
                    PerformanceDiagnosticTarget.Il,
                    analysis.Uri,
                    new SemanticSourceSpan(analysis.Uri, receiver.Line, receiver.Column, receiver.EndLine, receiver.EndColumn),
                    receiver.SymbolIdentity,
                    PerformanceReasonIds.IlReceiverTypeUnknown,
                    PerformanceHintEvidenceKind.Unknown,
                    "无法静态确定接收者类型",
                    "仅在类型固定时补充注解",
                    "call"),
                new PerformanceHint(
                    PerformanceDiagnosticTarget.Il,
                    analysis.Uri,
                    new SemanticSourceSpan(analysis.Uri, ambiguous.Line, ambiguous.Column, ambiguous.EndLine, ambiguous.EndColumn),
                    null,
                    PerformanceReasonIds.Insufficient,
                    PerformanceHintEvidenceKind.Unknown,
                    "调用目标尚不唯一，现有证据不足",
                    null,
                    "call")
            ];
        }
    }
}
