using Old8Lang.Semantic;

namespace Old8Lang.Tests.Runtime.Semantic;

/// <summary>
/// Runtime 侧契约：静态结果提供可按源码位置与符号身份核验的接收者证据和歧义调用证据；
/// 收集器保持目标过滤、只读分析与 U01 可见性。
/// </summary>
public class PerformanceDiagnosticsIlRuleContractTests
{
    private const string Source = """
        class Item {
            public func describe():string { return "item" }
        }
        func unknown(item) { return item.describe() }
        func pick(x:int):int { return x }
        func pick(x:string):string { return x }
        func ambiguous(v) { return pick(v) }
        """;

    private static StaticSemanticResult Analyze() =>
        StaticSemanticAnalysis.AnalyzeText(
            Source,
            uri: "file:///memory/perf-il-contract.old8",
            filePath: "perf-il-contract.old8",
            level: TypeCheckLevel.Checked,
            mode: SemanticTargetMode.Il);

    [Fact]
    public void Analysis_ProvidesDistinctUnknownReceiverAndAmbiguousCallEvidence()
    {
        var result = Analyze();

        Assert.False(result.HasErrors);
        Assert.NotNull(result.Snapshot);
        Assert.True(result.Snapshot!.IsReady);
        Assert.True(result.Snapshot.Project.TypeInference.Enabled);

        var unknownReceiver = Assert.Single(result.Evidence, item =>
            item.Kind == "call" &&
            item.Name == "item.describe" &&
            item.EvidenceKind == TypeEvidenceKind.Unknown &&
            item.UnknownReason == SemanticUnknownReason.TargetTypeUnknown);
        Assert.Contains(result.Evidence, item =>
            item.Kind == "identifier" &&
            item.Name == "item" &&
            item.EvidenceKind == TypeEvidenceKind.Unknown);

        var ambiguous = Assert.Single(result.Evidence, item =>
            item.Kind == "call" &&
            item.Name == "pick" &&
            item.EvidenceKind == TypeEvidenceKind.Unknown &&
            item.UnknownReason == SemanticUnknownReason.AmbiguousBinding);
        var candidates = Assert.IsAssignableFrom<IReadOnlyList<StaticCallCandidateInfo>>(ambiguous.CandidateDetails);
        Assert.Equal(2, candidates.Count);
        Assert.All(candidates, candidate =>
        {
            Assert.False(candidate.Selected);
            Assert.Equal("Ambiguous", candidate.Status);
            Assert.False(string.IsNullOrWhiteSpace(candidate.ParameterSignature));
        });
        Assert.NotEqual(unknownReceiver.Line, ambiguous.Line);
    }

    [Fact]
    public void Analysis_SameMethodKnownAndUnknownReceivers_ProvideVerifiableReceiverEvidence()
    {
        const string source = """
            class Item {
                public func describe():string { return "item" }
            }
            func run(known:Item, unknown):string {
                a <- known.describe()
                b <- unknown.describe()
                return a
            }
            """;
        var result = StaticSemanticAnalysis.AnalyzeText(
            source,
            uri: "file:///memory/perf-il-receiver.old8",
            filePath: "perf-il-receiver.old8",
            level: TypeCheckLevel.Checked,
            mode: SemanticTargetMode.Il);

        Assert.False(result.HasErrors);
        var unknownCall = Assert.Single(result.Evidence, item => item.Kind == "call" && item.Name == "unknown.describe");
        var unknownIdentifier = Assert.Single(result.Evidence, item => item.Kind == "identifier" && item.Name == "unknown");
        Assert.Equal(unknownCall.Line, unknownIdentifier.Line);
        Assert.Equal(unknownIdentifier.Column + unknownIdentifier.Name.Length, unknownCall.Column);
        Assert.False(string.IsNullOrWhiteSpace(unknownIdentifier.SymbolIdentity));
        Assert.Equal(TypeEvidenceKind.Unknown, unknownIdentifier.EvidenceKind);
        var knownIdentifier = Assert.Single(result.Evidence, item => item.Kind == "identifier" && item.Name == "known");
        Assert.Equal(TypeEvidenceKind.ExplicitAnnotation, knownIdentifier.EvidenceKind);
        Assert.Equal("Item", knownIdentifier.TypeName);
        Assert.DoesNotContain(result.Evidence, item => item.Kind == "call" && item.Name == "known.describe");
    }

    [Fact]
    public void Collector_KeepsDiagnosticsReadOnly_AndAppliesOnlyTargetHints()
    {
        var result = Analyze();
        var originalDiagnostics = result.Diagnostics.ToList();
        var originalEvidence = result.Evidence.ToList();
        var unknownReceiver = result.Evidence.First(item =>
            item.Kind == "call" && item.Name == "item.describe");
        var ambiguous = result.Evidence.First(item =>
            item.Kind == "call" && item.Name == "pick" && item.UnknownReason == SemanticUnknownReason.AmbiguousBinding);
        var rule = new DelegateRule("il-contract", context =>
        {
            var uri = context.Analysis.Uri;
            return
            [
                new PerformanceHint(
                    PerformanceDiagnosticTarget.Il,
                    uri,
                    new SemanticSourceSpan(uri, unknownReceiver.Line, unknownReceiver.Column,
                        unknownReceiver.EndLine, unknownReceiver.EndColumn),
                    null,
                    PerformanceReasonIds.IlReceiverTypeUnknown,
                    PerformanceHintEvidenceKind.Unknown,
                    "无法静态确定接收者类型",
                    "查看声明后复查",
                    "call"),
                new PerformanceHint(
                    PerformanceDiagnosticTarget.Il,
                    uri,
                    new SemanticSourceSpan(uri, ambiguous.Line, ambiguous.Column,
                        ambiguous.EndLine, ambiguous.EndColumn),
                    null,
                    PerformanceReasonIds.IlCallTargetAmbiguous,
                    PerformanceHintEvidenceKind.Unknown,
                    "调用目标尚不唯一",
                    "查看实参类型",
                    "call"),
                new PerformanceHint(
                    PerformanceDiagnosticTarget.Vm,
                    uri,
                    new SemanticSourceSpan(uri, 1, 0, 1, 0),
                    null,
                    PerformanceReasonIds.VmAsyncUnsupported,
                    PerformanceHintEvidenceKind.BackendRule,
                    "错误目标提示不应进入 IL 报告",
                    null,
                    "file")
            ];
        });

        var report = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result],
            Enabled: true,
            Rules: [rule]));

        Assert.Equal(originalDiagnostics, result.Diagnostics);
        Assert.Equal(originalEvidence, result.Evidence);
        Assert.True(report.IsComplete);
        Assert.Equal(2, report.Hints.Count);
        Assert.All(report.Hints, hint => Assert.Equal(PerformanceDiagnosticTarget.Il, hint.Target));
        Assert.Equal([PerformanceReasonIds.IlReceiverTypeUnknown, PerformanceReasonIds.IlCallTargetAmbiguous],
            report.Hints.Select(hint => hint.ReasonId));
        Assert.True(report.Hints[0].Range.Line < report.Hints[1].Range.Line);
    }

    [Fact]
    public void Collector_RuleProducedU01_DistinguishesUnknownFromCompleteZero()
    {
        var result = Analyze();
        var unknownRule = new DelegateRule("unknown", context =>
        [
            new PerformanceHint(
                PerformanceDiagnosticTarget.Il,
                context.Analysis.Uri,
                new SemanticSourceSpan(context.Analysis.Uri, 4, 27, 4, 27),
                null,
                PerformanceReasonIds.Insufficient,
                PerformanceHintEvidenceKind.Unknown,
                "现有静态证据不足，无法判断 IL 性能提示",
                null,
                "call")
        ]);
        var zeroRule = new DelegateRule("zero", _ => []);

        var unknownReport = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result],
            Enabled: true,
            Rules: [unknownRule]));
        var zeroReport = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result],
            Enabled: true,
            Rules: [zeroRule]));

        Assert.True(unknownReport.HasUnknowns);
        Assert.Single(unknownReport.Hints);
        Assert.Equal(PerformanceReasonIds.Insufficient, unknownReport.Hints[0].ReasonId);
        Assert.False(zeroReport.HasUnknowns);
        Assert.Empty(zeroReport.Hints);
        Assert.True(zeroReport.IsComplete);
    }

    private sealed class DelegateRule(string id, Func<PerformanceHintContext, IReadOnlyList<PerformanceHint>> evaluate)
        : IPerformanceHintRule
    {
        public string Id { get; } = id;

        public IReadOnlyList<PerformanceHint> Evaluate(PerformanceHintContext context) => evaluate(context);
    }
}
