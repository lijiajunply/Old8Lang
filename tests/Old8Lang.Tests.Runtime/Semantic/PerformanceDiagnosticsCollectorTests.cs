using Old8Lang.Semantic;

namespace Old8Lang.Tests.Runtime.Semantic;

public class PerformanceDiagnosticsCollectorTests
{
    private const string ValidSource = "// 中文注释\r\nfunc calc(x:int):int {\r\n    return x + 1\r\n}\r\nPrintLine(calc(1).ToStr())\r\n";

    private static StaticSemanticResult Analyze(
        string source,
        TypeCheckLevel level = TypeCheckLevel.Checked,
        SemanticTargetMode mode = SemanticTargetMode.Il,
        string? filePath = null)
    {
        var path = filePath ?? Path.Combine(Path.GetTempPath(), "old8-perf-p1", "main.old8");
        return StaticSemanticAnalysis.AnalyzeText(
            source,
            uri: TypeCheckConfig.ToFileUri(path),
            filePath: path,
            level: level,
            mode: mode,
            projectRoot: Path.Combine(Path.GetTempPath(), "old8-perf-p1-project"));
    }

    private static PerformanceHint EvidenceHint(
        StaticSemanticResult result,
        PerformanceDiagnosticTarget target,
        string reasonId,
        string? subject,
        PerformanceHintEvidenceKind evidenceKind,
        string detail,
        string? nodeKind = null)
    {
        var evidence = result.Evidence.First(item => item.Kind == "call-result");
        return new PerformanceHint(
            target,
            result.Uri,
            new SemanticSourceSpan(result.Uri, evidence.Line, evidence.Column, evidence.EndLine, evidence.EndColumn),
            subject,
            reasonId,
            evidenceKind,
            detail,
            subject is null ? "advice-node" : "advice-" + subject,
            nodeKind);
    }

    private static string Project(PerformanceDiagnosticReport report) =>
        string.Join(
            "\n",
            report.Hints.Select(hint =>
                $"{hint.Target}|{hint.Uri}|{hint.Range.Line}:{hint.Range.Column}-{hint.Range.EndLine}:{hint.Range.EndColumn}|{hint.SubjectId}|{hint.ReasonId}|{hint.EvidenceKind}|{hint.Detail}|{hint.Advice}")
            .Concat(report.Coverage.Select(scope =>
                $"scope|{scope.Uri}|{scope.Status}|{scope.Detail}|{scope.RulesApplied}")));

    [Fact]
    public void Collect_Disabled_DoesNotInvokeRulesOrReadCoverage()
    {
        var result = Analyze(ValidSource);
        var rule = new DelegateRule("counter", _ => []);

        var report = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result],
            Enabled: false,
            Rules: [rule]));

        Assert.False(report.Collected);
        Assert.Empty(report.Hints);
        Assert.Empty(report.Coverage);
        Assert.False(report.IsComplete);
        Assert.Equal(0, rule.Calls);
    }

    [Fact]
    public void Collect_CrlfChinesePaths_SortsDeduplicatesAndIgnoresOrderDuplicates()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), "old8-perf-p1", "中文目录");
        var customer = Path.Combine(baseDir, "客户.old8");
        var order = Path.Combine(baseDir, "订单.old8");
        var customerResult = Analyze(ValidSource, filePath: customer);
        var orderResult = Analyze(ValidSource, filePath: order);
        var rule = new DelegateRule("stable", context =>
        {
            var result = context.Analysis;
            var target = context.Target;
            return
            [
                EvidenceHint(result, target, "IL01", "same", PerformanceHintEvidenceKind.Inference, "B"),
                EvidenceHint(result, target, "IL01", "same", PerformanceHintEvidenceKind.Declaration, "A"),
                EvidenceHint(result, target, "IL01", "same", PerformanceHintEvidenceKind.Declaration, "A"),
                EvidenceHint(result, target, "IL01", "other", PerformanceHintEvidenceKind.Inference, "C"),
                EvidenceHint(result, target, "IL02", null, PerformanceHintEvidenceKind.Inference, "D", "call"),
                EvidenceHint(result, target, "IL02", null, PerformanceHintEvidenceKind.Inference, "E", "member")
            ];
        });

        var forward = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [customerResult, orderResult],
            Enabled: true,
            Rules: [rule]));
        var reversed = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [orderResult, customerResult, orderResult],
            Enabled: true,
            Rules: [rule]));

        Assert.Equal(Project(forward), Project(reversed));
        Assert.True(forward.IsComplete);
        Assert.Equal(2, forward.Coverage.Count);
        Assert.All(forward.Coverage, scope => Assert.Equal(PerformanceCoverageStatus.Complete, scope.Status));
        Assert.Equal(8, forward.Hints.Count);
        Assert.Equal(8, forward.Hints.Select(hint => (hint.Uri, hint.ReasonId, hint.SubjectId, hint.NodeKind)).Distinct().Count());
        Assert.All(forward.Hints, hint => Assert.Equal(5, hint.Range.Line));

        string[] inputUris = [customerResult.Uri, orderResult.Uri];
        string[] expectedOrder = [.. inputUris.OrderBy(uri => new Uri(uri).LocalPath.Replace('\\', '/'), StringComparer.Ordinal)];
        Assert.Equal<string>(expectedOrder.AsEnumerable(), forward.Coverage.Select(scope => scope.Uri));
        Assert.Equal(expectedOrder.SelectMany(uri => Enumerable.Repeat(uri, 4)), forward.Hints.Select(hint => hint.Uri));

        var strongest = Assert.Single(forward.Hints, hint =>
            hint.Uri == customerResult.Uri && hint.SubjectId == "same" && hint.ReasonId == "IL01");
        Assert.Equal(PerformanceHintEvidenceKind.Declaration, strongest.EvidenceKind);
        Assert.Equal("A", strongest.Detail);
        Assert.EndsWith("客户.old8", new Uri(customerResult.Uri).LocalPath);
        Assert.EndsWith("订单.old8", new Uri(orderResult.Uri).LocalPath);
    }

    [Fact]
    public void Collect_CurrentDynamicLevel_DocumentsWhetherInferenceIsAvailable()
    {
        var result = Analyze(ValidSource, TypeCheckLevel.Dynamic);
        Assert.True(result.Snapshot?.Project.TypeInference.Enabled);
        var rule = new DelegateRule("counter", context =>
        [
            EvidenceHint(context.Analysis, context.Target, "IL01", "item", PerformanceHintEvidenceKind.Declaration, "known")
        ]);

        var report = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result],
            Enabled: true,
            Rules: [rule]));

        Assert.Equal(1, rule.Calls);
        Assert.Single(report.Hints);
        Assert.DoesNotContain(report.Hints, hint => hint.ReasonId == PerformanceReasonIds.Insufficient);
        Assert.True(report.IsComplete);
    }

    [Fact]
    public void Collect_DynamicWithoutInference_DegradesToU01WithCheckedAdvice()
    {
        var result = Analyze(ValidSource, TypeCheckLevel.Dynamic);
        var snapshot = result.Snapshot!;
        var degraded = result with
        {
            Snapshot = snapshot with
            {
                Project = snapshot.Project with
                {
                    TypeInference = snapshot.Project.TypeInference with { Enabled = false }
                }
            }
        };
        var rule = new DelegateRule("counter", _ => []);

        var report = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [degraded],
            Enabled: true,
            Rules: [rule]));

        Assert.Equal(0, rule.Calls);
        var hint = Assert.Single(report.Hints);
        Assert.Equal(PerformanceReasonIds.Insufficient, hint.ReasonId);
        Assert.Equal(PerformanceHintEvidenceKind.Unknown, hint.EvidenceKind);
        Assert.Contains("当前检查级别未提供类型证据", hint.Detail);
        Assert.Contains("--type-check checked", hint.Advice);
        var scope = Assert.Single(report.Coverage);
        Assert.Equal(PerformanceCoverageStatus.Limited, scope.Status);
        Assert.False(scope.RulesApplied);
        Assert.False(report.IsComplete);
        Assert.Equal(degraded.Diagnostics, result.Diagnostics);
    }

    [Fact]
    public void Collect_SourceError_SkipsRulesAndPreservesExistingDiagnostics()
    {
        var result = Analyze("func broken(a:int {\r\n    return a\r\n}\r\n");
        var originalDiagnostics = result.Diagnostics.ToList();
        var rule = new DelegateRule("counter", _ => []);

        var report = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result],
            Enabled: true,
            Rules: [rule]));

        Assert.Equal(0, rule.Calls);
        Assert.Empty(report.Hints);
        var scope = Assert.Single(report.Coverage);
        Assert.Equal(PerformanceCoverageStatus.NotAnalyzed, scope.Status);
        Assert.Contains("源码解析失败", scope.Detail);
        Assert.False(scope.RulesApplied);
        Assert.False(report.IsComplete);
        Assert.Equal(originalDiagnostics, result.Diagnostics);
    }

    [Fact]
    public void Collect_StrictSemanticError_SkipsRulesAndDoesNotUpgradeDiagnostics()
    {
        var source = """
            func pick(x:int):int { return x }
            func pick(x:string):string { return x }
            func use(v) {
                r <- pick(v)
                return r
            }
            """;
        var result = Analyze(source, TypeCheckLevel.Strict);
        Assert.True(result.HasErrors);
        var originalDiagnostics = result.Diagnostics.ToList();
        var rule = new DelegateRule("counter", _ => []);

        var report = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result],
            Enabled: true,
            Rules: [rule]));

        Assert.Equal(0, rule.Calls);
        Assert.Empty(report.Hints);
        var scope = Assert.Single(report.Coverage);
        Assert.Equal(PerformanceCoverageStatus.NotAnalyzed, scope.Status);
        Assert.Contains("源码存在错误", scope.Detail);
        Assert.Equal(originalDiagnostics, result.Diagnostics);
        Assert.All(result.Diagnostics, diagnostic => Assert.Equal(StaticSemanticDiagnosticSeverity.Error, diagnostic.Severity));
    }

    [Fact]
    public void Collect_MissingSnapshot_DegradesToU01WithoutInvokingRules()
    {
        var result = Analyze(ValidSource) with { Snapshot = null };
        var rule = new DelegateRule("counter", _ => []);

        var report = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result],
            Enabled: true,
            Rules: [rule]));

        Assert.Equal(0, rule.Calls);
        var hint = Assert.Single(report.Hints);
        Assert.Equal(PerformanceReasonIds.Insufficient, hint.ReasonId);
        Assert.Contains("缺少完整语义快照", hint.Detail);
        Assert.Equal(PerformanceCoverageStatus.Limited, Assert.Single(report.Coverage).Status);
        Assert.True(report.Collected);
        Assert.False(report.IsComplete);
    }

    [Fact]
    public void Collect_ExternalModules_DegradesButKeepsLocalRuleResults()
    {
        var result = Analyze(ValidSource) with { ExternalModules = ["外部模块"] };
        var rule = new DelegateRule("local", context =>
        [
            EvidenceHint(context.Analysis, context.Target, "IL01", "local", PerformanceHintEvidenceKind.Declaration, "local")
        ]);

        var report = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result],
            Enabled: true,
            Rules: [rule]));

        Assert.Equal(1, rule.Calls);
        Assert.Equal(2, report.Hints.Count);
        var unknown = Assert.Single(report.Hints, hint => hint.ReasonId == PerformanceReasonIds.Insufficient);
        Assert.Contains("外部模块", unknown.Detail);
        Assert.Contains("仅对本地可证明事实", unknown.Detail);
        Assert.Contains(report.Hints, hint => hint.ReasonId == "IL01");
        var scope = Assert.Single(report.Coverage);
        Assert.Equal(PerformanceCoverageStatus.Limited, scope.Status);
        Assert.True(scope.RulesApplied);
        Assert.False(report.IsComplete);
    }

    [Fact]
    public void Collect_RuleFailure_DegradesAndKeepsSuccessfulRules()
    {
        var result = Analyze(ValidSource);
        var broken = new DelegateRule("broken", _ => throw new InvalidOperationException("boom"));
        var healthy = new DelegateRule("healthy", context =>
        [
            EvidenceHint(context.Analysis, context.Target, "IL01", "ok", PerformanceHintEvidenceKind.Declaration, "ok")
        ]);

        var report = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result],
            Enabled: true,
            Rules: [broken, healthy]));

        Assert.Equal(2, report.Hints.Count);
        var unknown = Assert.Single(report.Hints, hint => hint.ReasonId == PerformanceReasonIds.Insufficient);
        Assert.Contains("broken", unknown.Detail);
        Assert.Contains("报告不完整", unknown.Detail);
        Assert.Contains(report.Hints, hint => hint.ReasonId == "IL01");
        var scope = Assert.Single(report.Coverage);
        Assert.Equal(PerformanceCoverageStatus.Limited, scope.Status);
        Assert.Contains("规则 'broken' 执行失败", scope.Detail);
        Assert.True(scope.RulesApplied);
        Assert.False(report.IsComplete);
    }

    [Fact]
    public void Collect_NoRulesVsNoFindings_DistinguishesUnknownFromCompleteZero()
    {
        var result = Analyze(ValidSource);

        var noRules = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Vm,
            [result],
            Enabled: true));
        var noFindings = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Vm,
            [result],
            Enabled: true,
            Rules: [new DelegateRule("noop", _ => [])]));

        var unknown = Assert.Single(noRules.Hints);
        Assert.Equal(PerformanceReasonIds.Insufficient, unknown.ReasonId);
        Assert.Equal(PerformanceDiagnosticTarget.Vm, unknown.Target);
        Assert.Equal(PerformanceCoverageStatus.Limited, Assert.Single(noRules.Coverage).Status);
        Assert.False(noRules.IsComplete);
        Assert.Empty(noFindings.Hints);
        Assert.True(noFindings.IsComplete);
        Assert.False(noFindings.HasUnknowns);
        Assert.Equal(PerformanceCoverageStatus.Complete, Assert.Single(noFindings.Coverage).Status);
    }

    [Fact]
    public void Collect_ExternalModulesAndNoRules_KeepsBothFileDegradations()
    {
        var result = Analyze(ValidSource) with { ExternalModules = ["外部模块"] };

        var report = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result],
            Enabled: true));

        Assert.Equal(2, report.Hints.Count);
        var external = Assert.Single(report.Hints, hint => hint.Detail.Contains("外部模块", StringComparison.Ordinal));
        Assert.Contains("仅对本地可证明事实", external.Detail);
        var noRules = Assert.Single(report.Hints, hint => hint.Detail.Contains("尚未提供纯判定规则", StringComparison.Ordinal));
        Assert.All(report.Hints, hint =>
        {
            Assert.Equal(PerformanceReasonIds.Insufficient, hint.ReasonId);
            Assert.Equal(PerformanceHintEvidenceKind.Unknown, hint.EvidenceKind);
            Assert.Equal("file", hint.NodeKind);
            Assert.False(string.IsNullOrWhiteSpace(hint.SubjectId));
        });
        Assert.NotEqual(external.SubjectId, noRules.SubjectId);
        var scope = Assert.Single(report.Coverage);
        Assert.Equal(PerformanceCoverageStatus.Limited, scope.Status);
        Assert.Contains("存在未分析的外部模块", scope.Detail);
        Assert.Contains("当前目标后端尚未提供纯判定规则", scope.Detail);
        Assert.False(scope.RulesApplied);
        Assert.False(report.IsComplete);
    }

    [Fact]
    public void Collect_ExternalModulesAndRuleFailures_KeepsExternalAndEachFailure()
    {
        var result = Analyze(ValidSource) with { ExternalModules = ["外部模块"] };
        var throwing = new DelegateRule("throws", _ => throw new InvalidOperationException("boom"));
        var returningNull = new DelegateRule("returns-null", _ => null!);
        var healthy = new DelegateRule("healthy", context =>
        [
            EvidenceHint(context.Analysis, context.Target, "IL01", "ok", PerformanceHintEvidenceKind.Declaration, "ok")
        ]);

        var report = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result],
            Enabled: true,
            Rules: [throwing, returningNull, healthy]));

        Assert.Equal(4, report.Hints.Count);
        Assert.Contains(report.Hints, hint => hint.Detail.Contains("外部模块", StringComparison.Ordinal));
        Assert.Contains(report.Hints, hint => hint.Detail.Contains("'throws' 执行失败", StringComparison.Ordinal));
        Assert.Contains(report.Hints, hint => hint.Detail.Contains("'returns-null' 执行失败", StringComparison.Ordinal));
        Assert.Contains(report.Hints, hint => hint.ReasonId == "IL01");
        var unknowns = report.Hints.Where(hint => hint.ReasonId == PerformanceReasonIds.Insufficient).ToList();
        Assert.Equal(3, unknowns.Count);
        Assert.Equal(3, unknowns.Select(hint => hint.SubjectId).Distinct(StringComparer.Ordinal).Count());
        var scope = Assert.Single(report.Coverage);
        Assert.Equal(PerformanceCoverageStatus.Limited, scope.Status);
        Assert.Contains("存在未分析的外部模块", scope.Detail);
        Assert.Contains("规则 'throws' 执行失败", scope.Detail);
        Assert.Contains("规则 'returns-null' 执行失败", scope.Detail);
        Assert.True(scope.RulesApplied);
        Assert.False(report.IsComplete);
    }

    [Fact]
    public void Collect_MultipleRuleFailures_KeepsEachFailureAndIsStableAcrossInputOrder()
    {
        var result = Analyze(ValidSource);
        var alpha = new DelegateRule("alpha", _ => throw new InvalidOperationException("a"));
        var beta = new DelegateRule("beta", _ => null!);
        var gamma = new DelegateRule("gamma", _ => throw new InvalidOperationException("g"));

        var forward = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result],
            Enabled: true,
            Rules: [gamma, alpha, beta]));
        var repeated = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [result, result],
            Enabled: true,
            Rules: [beta, gamma, alpha]));

        Assert.Equal(Project(forward), Project(repeated));
        Assert.Equal(3, forward.Hints.Count);
        Assert.All(forward.Hints, hint => Assert.Equal(PerformanceReasonIds.Insufficient, hint.ReasonId));
        Assert.Equal(
            ["file:rule-failed:alpha", "file:rule-failed:beta", "file:rule-failed:gamma"],
            forward.Hints.Select(hint => hint.SubjectId));
        Assert.Contains(forward.Hints, hint => hint.Detail.Contains("'alpha' 执行失败", StringComparison.Ordinal));
        Assert.Contains(forward.Hints, hint => hint.Detail.Contains("'beta' 执行失败", StringComparison.Ordinal));
        Assert.Contains(forward.Hints, hint => hint.Detail.Contains("'gamma' 执行失败", StringComparison.Ordinal));
        var scope = Assert.Single(forward.Coverage);
        Assert.Equal(PerformanceCoverageStatus.Limited, scope.Status);
        Assert.False(scope.RulesApplied);
        Assert.False(forward.IsComplete);
    }

    private sealed class DelegateRule(string id, Func<PerformanceHintContext, IReadOnlyList<PerformanceHint>> evaluate)
        : IPerformanceHintRule
    {
        public string Id { get; } = id;

        public int Calls { get; private set; }

        public IReadOnlyList<PerformanceHint> Evaluate(PerformanceHintContext context)
        {
            Calls++;
            return evaluate(context);
        }
    }
}
