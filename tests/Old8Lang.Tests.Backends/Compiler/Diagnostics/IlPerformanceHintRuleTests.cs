using Old8Lang.Compiler.Diagnostics;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Interpreter;
using Old8Lang.Semantic;

namespace Old8Lang.Tests.Backends.Compiler.Diagnostics;

/// <summary>
/// IL 纯规则对照真实后端最终决策：直接调用、动态接收者、重载选择与目标签名 Lambda。
/// 规则只输出静态证据结论，不把提示当成后端必然行为承诺。
/// </summary>
public class IlPerformanceHintRuleTests
{
    private const string Uri = "file:///memory/perf-il.old8";
    private const string FileName = "perf-il.old8";

    private static StaticSemanticResult Analyze(
        string source,
        TypeCheckLevel level = TypeCheckLevel.Checked,
        string? filePath = null,
        StaticSemanticAnalysisCache? cache = null)
    {
        var path = filePath ?? FileName;
        var uri = filePath is null ? Uri : TypeCheckConfig.ToFileUri(path);
        return StaticSemanticAnalysis.AnalyzeText(
            source,
            uri: uri,
            filePath: path,
            level: level,
            mode: SemanticTargetMode.Il,
            cache: cache,
            projectRoot: filePath is null ? null : Path.Combine(Path.GetTempPath(), "old8-perf-p2"));
    }

    private static string GenerateSource(string source) =>
        RoslynIlCompiler.GenerateSource(new LangInterpreter().Build(source, FileName), FileName);

    private static IReadOnlyList<PerformanceHint> Evaluate(StaticSemanticResult analysis) =>
        new IlPerformanceHintRule().Evaluate(new PerformanceHintContext(PerformanceDiagnosticTarget.Il, analysis));

    private static PerformanceDiagnosticReport Collect(params StaticSemanticResult[] files) =>
        PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            files,
            Enabled: true,
            Rules: [new IlPerformanceHintRule()]));

    private static string Project(PerformanceDiagnosticReport report) =>
        string.Join(
            "\n",
            report.Hints.Select(hint =>
                    $"{hint.Target}|{hint.Uri}|{hint.Range.Line}:{hint.Range.Column}-{hint.Range.EndLine}:{hint.Range.EndColumn}|{hint.SubjectId}|{hint.ReasonId}|{hint.EvidenceKind}|{hint.Detail}|{hint.Advice}")
                .Concat(report.Coverage.Select(scope =>
                    $"scope|{scope.Uri}|{scope.Status}|{scope.Detail}|{scope.RulesApplied}")));

    private static string[] GeneratedLines(string generated) =>
        generated.ReplaceLineEndings("\n").Split('\n');

    private static string SingleGeneratedLine(string generated, string marker) =>
        Assert.Single(GeneratedLines(generated), line => line.Contains(marker, StringComparison.Ordinal));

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
    public void DirectCall_EmitsNoHints_AndBackendFinalSourceUsesTypedDirectCall()
    {
        const string source = """
            func add(a:int, b:int):int { return a + b }
            func run():int { return add(1, 2) }
            """;
        var analysis = Analyze(source);
        var hints = Evaluate(analysis);
        var generated = GenerateSource(source);
        Assert.Empty(hints);
        Assert.Contains("__fnT_add(", generated);
        Assert.DoesNotContain("IlBuiltInBridge.InvokeInstance(", generated);
        Assert.DoesNotContain("IlOverloadResolver.Invoke(", generated);
    }

    [Fact]
    public void SameMethod_KnownAndUnknownReceiver_OnlyUnknownEmitsIl01_AndGeneratedLinesDiffer()
    {
        const string source = """
            class Item {
                public name:string
                public func describe():string { return this.name }
            }
            func run(known:Item, unknown):string {
                a <- known.describe()
                b <- unknown.describe()
                return a
            }
            """;
        var analysis = Analyze(source);
        var hints = Evaluate(analysis);
        var knownLine = LineOf(source, "known.describe()");
        var unknownLine = LineOf(source, "unknown.describe()");
        var generated = GenerateSource(source);
        var hint = Assert.Single(hints);
        Assert.Equal(PerformanceDiagnosticTarget.Il, hint.Target);
        Assert.Equal(PerformanceReasonIds.IlReceiverTypeUnknown, hint.ReasonId);
        Assert.Equal(PerformanceHintEvidenceKind.Unknown, hint.EvidenceKind);
        Assert.Equal(unknownLine, hint.Range.Line);
        Assert.Contains("无法静态确定接收者", hint.Detail, StringComparison.Ordinal);
        Assert.Contains("'unknown'", hint.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("必然", hint.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("直接调用", hint.Detail, StringComparison.Ordinal);
        Assert.Contains("仅在类型确实固定为单一类型时", hint.Advice, StringComparison.Ordinal);
        var knownGenerated = SingleGeneratedLine(generated, ".__mI0_describe();");
        Assert.Contains($"\"{FileName}\", {knownLine},", knownGenerated);
        Assert.DoesNotContain("InvokeInstance", knownGenerated);
        var unknownGenerated = SingleGeneratedLine(generated, "IlBuiltInBridge.InvokeInstance(");
        Assert.Contains($"SourcePosition({unknownLine},", unknownGenerated);
        Assert.Contains("\"describe\"", unknownGenerated);
    }

    [Fact]
    public void DynamicBoundaryReceiver_EmitsIl01_WithoutClaimingBackendDispatchKind()
    {
        const string source = """
            func use(item:any):string { return item.describe() }
            """;
        var analysis = Analyze(source);
        var hints = Evaluate(analysis);
        var generated = GenerateSource(source);
        var hint = Assert.Single(hints);
        Assert.Equal(PerformanceReasonIds.IlReceiverTypeUnknown, hint.ReasonId);
        Assert.Equal(PerformanceHintEvidenceKind.Unknown, hint.EvidenceKind);
        Assert.Contains("无法静态确定接收者", hint.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("动态分派", hint.Detail, StringComparison.Ordinal);
        var generatedLine = SingleGeneratedLine(generated, "IlBuiltInBridge.InvokeInstance(");
        Assert.Contains($"SourcePosition({LineOf(source, "item.describe()")},", generatedLine);
    }

    [Fact]
    public void OverloadSelection_AmbiguousCallDegradesToU01_AndBackendUsesResolverForBothCalls()
    {
        const string source = """
            func pick(x:int):int { return x }
            func pick(x:string):string { return x }
            func ambiguous(v) {
                r <- pick(v)
                return r
            }
            func selected() {
                r <- pick(1)
                return r
            }
            """;
        var analysis = Analyze(source);
        var hints = Evaluate(analysis);
        var generated = GenerateSource(source);
        var ambiguousLine = LineOf(source, "pick(v)");
        var selectedLine = LineOf(source, "pick(1)");
        var hint = Assert.Single(hints);
        Assert.Equal(PerformanceReasonIds.Insufficient, hint.ReasonId);
        Assert.Equal(PerformanceHintEvidenceKind.Unknown, hint.EvidenceKind);
        Assert.Equal(ambiguousLine, hint.Range.Line);
        Assert.Contains("静态证据不足", hint.Detail, StringComparison.Ordinal);
        Assert.Null(hint.Advice);
        Assert.DoesNotContain("调用目标尚不唯一", hint.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("实参类型", hint.Detail, StringComparison.Ordinal);
        var resolverLines = GeneratedLines(generated)
            .Where(line => line.Contains("IlOverloadResolver.Invoke(\"pick\"", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(2, resolverLines.Count);
        Assert.Contains(resolverLines, line => line.Contains($"SourcePosition({ambiguousLine},", StringComparison.Ordinal));
        Assert.Contains(resolverLines, line => line.Contains($"SourcePosition({selectedLine},", StringComparison.Ordinal));
        Assert.All(resolverLines, line => Assert.Contains("IlOverloadCandidate", line, StringComparison.Ordinal));
    }

    [Fact]
    public void CrossScopeSameName_KnownReceiverDynamicMember_OnlyUnknownLineEmitsIl01()
    {
        const string source = """
            class Holder {
                public payload:any
                public func describe():string { return "holder" }
            }
            func known(item:Holder):any {
                x <- item.payload
                return x
            }
            func unknown(item):string {
                return item.describe()
            }
            """;
        var analysis = Analyze(source);
        var hints = Evaluate(analysis);
        var knownLine = LineOf(source, "x <- item.payload");
        var unknownLine = LineOf(source, "return item.describe()");
        var generated = GenerateSource(source);
        var hint = Assert.Single(hints);
        Assert.Equal(PerformanceReasonIds.IlReceiverTypeUnknown, hint.ReasonId);
        Assert.Equal(unknownLine, hint.Range.Line);
        Assert.NotEqual(knownLine, hint.Range.Line);
        var knownGenerated = SingleGeneratedLine(generated, "NullMember(\"payload\"");
        Assert.Contains($"\"{FileName}\", {knownLine},", knownGenerated);
        Assert.DoesNotContain("InvokeInstance", knownGenerated);
        Assert.DoesNotContain("GetMember", knownGenerated);
        Assert.Contains(".__f_payload", knownGenerated);
        var unknownGenerated = SingleGeneratedLine(generated, "IlBuiltInBridge.InvokeInstance(");
        Assert.Contains($"SourcePosition({unknownLine},", unknownGenerated);
    }

    [Fact]
    public void NamedDynamic_KnownReceiverWithDynamicMember_DoesNotProduceIl01()
    {
        const string source = """
            class Holder {
                public payload:any
            }
            func use(item:Holder):any { return item.payload }
            """;
        var analysis = Analyze(source);
        Assert.Empty(Evaluate(analysis));
        var receiver = Assert.Single(analysis.Evidence, item => item.Kind == "identifier" && item.Name == "item");
        var member = Assert.Single(analysis.Evidence, item =>
            item.Kind == "member" && item.Name == "item.payload" && item.EvidenceKind != TypeEvidenceKind.Unknown);
        var renamed = analysis with
        {
            Evidence = [.. analysis.Evidence.Select(item => item == receiver
                ? item with { Name = "dynamic" }
                : item == member
                    ? item with
                    {
                        Name = "dynamic.payload",
                        Column = receiver.Column + "dynamic".Length,
                        SymbolIdentity = null,
                        DeclarationIdentity = null
                    }
                    : item)]
        };
        Assert.Empty(Evaluate(renamed));
    }

    [Fact]
    public void MemberAccess_UnknownAndDynamicReceivers_EmitIl01_AndBackendUsesGetMember()
    {
        const string unknownSource = """
            class Item {
                public name:string
            }
            func use(item):string { return item.name }
            """;
        var unknownLine = LineOf(unknownSource, "return item.name");
        var unknownHint = Assert.Single(Evaluate(Analyze(unknownSource)));
        Assert.Equal(PerformanceReasonIds.IlReceiverTypeUnknown, unknownHint.ReasonId);
        Assert.Equal(unknownLine, unknownHint.Range.Line);
        Assert.Equal("member", unknownHint.NodeKind);
        var unknownGenerated = SingleGeneratedLine(GenerateSource(unknownSource), "IlBuiltInBridge.GetMember(");
        Assert.Contains($"SourcePosition({unknownLine},", unknownGenerated);
        Assert.Contains("\"name\"", unknownGenerated);
        const string dynamicSource = """
            func use(item:any):any { return item.name }
            """;
        var dynamicLine = LineOf(dynamicSource, "return item.name");
        var dynamicHint = Assert.Single(Evaluate(Analyze(dynamicSource)));
        Assert.Equal(PerformanceReasonIds.IlReceiverTypeUnknown, dynamicHint.ReasonId);
        Assert.Equal(dynamicLine, dynamicHint.Range.Line);
        Assert.Equal("member", dynamicHint.NodeKind);
        var dynamicGenerated = SingleGeneratedLine(GenerateSource(dynamicSource), "IlBuiltInBridge.GetMember(");
        Assert.Contains($"SourcePosition({dynamicLine},", dynamicGenerated);
    }

    [Fact]
    public void DynamicExpressionReceiverWithoutIdentifierEvidence_DegradesToU01()
    {
        const string source = """
            func source():any { return 1 }
            func useCall():any { return source().describe() }
            func useMember():any { return source().field }
            """;
        var analysis = Analyze(source);
        var hints = Evaluate(analysis);
        var callLine = LineOf(source, "source().describe()");
        var memberLine = LineOf(source, "source().field");
        var generated = GenerateSource(source);
        Assert.Equal(2, hints.Count);
        Assert.All(hints, hint =>
        {
            Assert.Equal(PerformanceReasonIds.Insufficient, hint.ReasonId);
            Assert.Equal(PerformanceHintEvidenceKind.Unknown, hint.EvidenceKind);
            Assert.Contains("静态证据不足", hint.Detail, StringComparison.Ordinal);
            Assert.Null(hint.Advice);
        });
        Assert.Equal([callLine, memberLine], hints.Select(hint => hint.Range.Line));
        Assert.DoesNotContain(hints, hint => hint.ReasonId is PerformanceReasonIds.IlReceiverTypeUnknown or PerformanceReasonIds.IlCallTargetAmbiguous);
        var callGenerated = SingleGeneratedLine(generated, "IlBuiltInBridge.InvokeInstance(");
        Assert.Contains($"SourcePosition({callLine},", callGenerated);
        var memberGenerated = SingleGeneratedLine(generated, "IlBuiltInBridge.GetMember(");
        Assert.Contains($"SourcePosition({memberLine},", memberGenerated);
    }

    [Fact]
    public void InferredWithoutExplicitAnnotations_NoFalseHints()
    {
        const string source = """
            class Item {
                public name:string
                public func describe():string { return this.name }
            }
            func inferredReceiver():string {
                item <- Item()
                return item.describe()
            }
            func pick(x:int):int { return x }
            func pick(x:string):string { return x }
            func inferredArgument():int {
                v <- 1
                return pick(v)
            }
            """;
        var analysis = Analyze(source);
        var hints = Evaluate(analysis);
        var generated = GenerateSource(source);
        Assert.False(analysis.HasErrors);
        Assert.Contains(analysis.Evidence, item => item.Kind == "identifier" && item.Name == "item" &&
            item.EvidenceKind == TypeEvidenceKind.Inferred && item.TypeName == "Item");
        Assert.Contains(analysis.Evidence, item => item.Kind == "call-result" && item.Name == "pick" &&
            item.TypeName == "int" && item.CandidateDetails?.Any(candidate => candidate.Selected) == true);
        Assert.Empty(hints);
        Assert.Contains("IlBuiltInBridge.InvokeInstance(", generated);
        Assert.Contains("IlOverloadResolver.Invoke(\"pick\"", generated);
    }

    [Fact]
    public void TargetSignatureLambda_NoFalseHints_AndBackendKeepsCallableInvocation()
    {
        const string source = """
            func apply(f:function<int, int>, x:int):int { return f(x) }
            func run():int {
                return apply((x) -> { return x + 1 }, 1)
            }
            """;
        var analysis = Analyze(source);
        var hints = Evaluate(analysis);
        var generated = GenerateSource(source);
        Assert.Empty(hints);
        Assert.Contains("IlCallable", generated);
        Assert.DoesNotContain("__dl_", generated);
    }

    [Fact]
    public void MissingCandidateEvidence_EmitsU01InsteadOfIl02()
    {
        const string source = """
            func pick(x:int):int { return x }
            func pick(x:string):string { return x }
            func ambiguous(v) { return pick(v) }
            """;
        var baseline = Analyze(source);
        var missing = baseline with
        {
            Evidence =
            [
                .. baseline.Evidence
                    .Where(item => item.Kind != "call" || item.CandidateDetails is null || item.CandidateDetails.Count == 0)
                    .Append(new StaticSemanticEvidence(
                        "call",
                        "pick",
                        Uri,
                        3,
                        29,
                        3,
                        29,
                        "unknown",
                        SemanticNullability.Unknown,
                        TypeEvidenceKind.Unknown,
                        SemanticUnknownReason.AmbiguousBinding,
                        "候选证据缺失",
                        null,
                        null,
                        null,
                        CandidateDetails: null))
            ]
        };
        var hints = Evaluate(missing);
        var hint = Assert.Single(hints);
        Assert.Equal(PerformanceReasonIds.Insufficient, hint.ReasonId);
        Assert.Equal(PerformanceHintEvidenceKind.Unknown, hint.EvidenceKind);
        Assert.Equal(3, hint.Range.Line);
        Assert.Contains("静态证据不足", hint.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("动态分派", hint.Detail, StringComparison.Ordinal);
        Assert.NotEqual(PerformanceReasonIds.IlCallTargetAmbiguous, hint.ReasonId);
    }

    [Fact]
    public void MissingSnapshotOrDisabledInference_EmitsFileU01()
    {
        const string source = "func add(a:int, b:int):int { return a + b }";
        var baseline = Analyze(source);
        var withoutSnapshot = baseline with { Snapshot = null };
        var snapshot = baseline.Snapshot!;
        var withoutInference = baseline with
        {
            Snapshot = snapshot with
            {
                Project = snapshot.Project with
                {
                    TypeInference = snapshot.Project.TypeInference with { Enabled = false }
                }
            }
        };
        var missing = Assert.Single(Evaluate(withoutSnapshot));
        Assert.Equal(PerformanceReasonIds.Insufficient, missing.ReasonId);
        Assert.Equal("file", missing.NodeKind);
        Assert.Contains("缺少完整语义快照", missing.Detail, StringComparison.Ordinal);
        var disabled = Assert.Single(Evaluate(withoutInference));
        Assert.Equal(PerformanceReasonIds.Insufficient, disabled.ReasonId);
        Assert.Equal("file", disabled.NodeKind);
        Assert.Contains("类型证据", disabled.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void RealRule_DynamicLevel_UsesAvailableEvidenceAndDegradesWhenUnavailable()
    {
        const string source = "func use(item):string { return item.describe() }";
        var dynamicResult = Analyze(source, TypeCheckLevel.Dynamic);
        Assert.True(dynamicResult.Snapshot!.Project.TypeInference.Enabled);
        var hint = Assert.Single(Evaluate(dynamicResult));
        Assert.Equal(PerformanceReasonIds.IlReceiverTypeUnknown, hint.ReasonId);
        Assert.Equal(LineOf(source, "item.describe()"), hint.Range.Line);
        var report = Collect(dynamicResult);
        Assert.True(report.IsComplete);
        Assert.False(report.HasUnknowns);
        Assert.Equal(PerformanceReasonIds.IlReceiverTypeUnknown, Assert.Single(report.Hints).ReasonId);
        var snapshot = dynamicResult.Snapshot;
        var degraded = dynamicResult with
        {
            Snapshot = snapshot with
            {
                Project = snapshot.Project with
                {
                    TypeInference = snapshot.Project.TypeInference with { Enabled = false }
                }
            }
        };
        var degradedDirect = Assert.Single(Evaluate(degraded));
        Assert.Equal(PerformanceReasonIds.Insufficient, degradedDirect.ReasonId);
        Assert.Equal("file", degradedDirect.NodeKind);
        Assert.Contains("当前检查级别未提供类型证据", degradedDirect.Detail, StringComparison.Ordinal);
        var degradedReport = Collect(degraded);
        Assert.False(degradedReport.IsComplete);
        Assert.True(degradedReport.HasUnknowns);
        var degradedHint = Assert.Single(degradedReport.Hints);
        Assert.Equal(PerformanceReasonIds.Insufficient, degradedHint.ReasonId);
        Assert.Contains("--type-check checked", degradedHint.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public void RealRule_HasErrors_SkipsHintsAndCollectorPreservesDiagnostics()
    {
        const string source = "func broken(a:int):int { return \"oops\" }";
        var result = Analyze(source, TypeCheckLevel.Strict);
        Assert.True(result.HasErrors);
        Assert.Empty(Evaluate(result));
        var originalDiagnostics = result.Diagnostics.ToList();
        var originalEvidence = result.Evidence.ToList();
        var report = Collect(result);
        Assert.Empty(report.Hints);
        Assert.False(report.IsComplete);
        var scope = Assert.Single(report.Coverage);
        Assert.Equal(PerformanceCoverageStatus.NotAnalyzed, scope.Status);
        Assert.False(scope.RulesApplied);
        Assert.Contains("源码存在错误", scope.Detail, StringComparison.Ordinal);
        Assert.Equal(originalDiagnostics, result.Diagnostics);
        Assert.Equal(originalEvidence, result.Evidence);
    }

    [Fact]
    public void Collector_RealRule_StableAcrossInputOrderDuplicateAndCacheReuse()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), "old8-perf-p2", "中文目录");
        var customerPath = Path.Combine(baseDir, "客户.old8");
        var orderPath = Path.Combine(baseDir, "订单.old8");
        var source = """
            // 中文注释
            class Item {
                public name:string
                public func describe():string { return this.name }
            }
            func unknown(item):string { return item.describe() }
            func pick(x:int):int { return x }
            func pick(x:string):string { return x }
            func ambiguous(v) {
                r <- pick(v)
                return r
            }
            """.ReplaceLineEndings("\r\n");
        var cache = new StaticSemanticAnalysisCache();
        var customer = Analyze(source, filePath: customerPath, cache: cache);
        var customerReuse = Analyze(source, filePath: customerPath, cache: cache);
        var order = Analyze(source, filePath: orderPath, cache: cache);
        Assert.Equal(customer.Fingerprint, customerReuse.Fingerprint);
        Assert.Equal(customer.CacheKey, customerReuse.CacheKey);
        var originalDiagnostics = new[] { customer, customerReuse, order }
            .Select(item => item.Diagnostics.ToList()).ToArray();
        var originalEvidence = new[] { customer, customerReuse, order }
            .Select(item => item.Evidence.ToList()).ToArray();
        IPerformanceHintRule[] rules = [new IlPerformanceHintRule(), new IlPerformanceHintRule()];
        var forward = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [order, customer, customerReuse],
            Enabled: true,
            Rules: rules));
        var reversed = PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            PerformanceDiagnosticTarget.Il,
            [customerReuse, order, customer],
            Enabled: true,
            Rules: rules));
        Assert.Equal(Project(forward), Project(reversed));
        Assert.Equal(2, forward.Coverage.Count);
        Assert.True(forward.IsComplete);
        Assert.True(forward.HasUnknowns);
        Assert.Equal(4, forward.Hints.Count);
        Assert.Equal(2, forward.Hints.Count(hint => hint.ReasonId == PerformanceReasonIds.IlReceiverTypeUnknown));
        Assert.Equal(2, forward.Hints.Count(hint => hint.ReasonId == PerformanceReasonIds.Insufficient));
        Assert.All(forward.Hints, hint => Assert.Equal(PerformanceDiagnosticTarget.Il, hint.Target));
        Assert.All(forward.Coverage, scope =>
        {
            Assert.Equal(PerformanceCoverageStatus.Complete, scope.Status);
            Assert.True(scope.RulesApplied);
        });
        var expectedUris = new[] { customer.Uri, order.Uri }
            .OrderBy(uri => new Uri(uri).LocalPath.Replace('\\', '/'), StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expectedUris, forward.Coverage.Select(scope => scope.Uri));
        var expectedLines = new[] { LineOf(source, "item.describe()"), LineOf(source, "pick(v)") };
        foreach (var group in forward.Hints.GroupBy(hint => hint.Uri))
            Assert.Equal(expectedLines, group.Select(hint => hint.Range.Line));
        var inputs = new[] { customer, customerReuse, order };
        for (var index = 0; index < inputs.Length; index++)
        {
            Assert.Equal(originalDiagnostics[index], inputs[index].Diagnostics);
            Assert.Equal(originalEvidence[index], inputs[index].Evidence);
        }
    }

    [Fact]
    public void Collector_RealRule_ExternalModulesDegradeCoverageButKeepLocalHints()
    {
        const string source = "func unknown(item):string { return item.describe() }";
        var result = Analyze(source) with { ExternalModules = ["外部模块"] };
        var report = Collect(result);
        Assert.False(report.IsComplete);
        Assert.True(report.HasUnknowns);
        var external = Assert.Single(report.Hints, hint => hint.SubjectId == "file:external-modules");
        Assert.Equal(PerformanceReasonIds.Insufficient, external.ReasonId);
        Assert.Contains("外部模块", external.Detail, StringComparison.Ordinal);
        var local = Assert.Single(report.Hints, hint => hint.ReasonId == PerformanceReasonIds.IlReceiverTypeUnknown);
        Assert.Equal(LineOf(source, "item.describe()"), local.Range.Line);
        var scope = Assert.Single(report.Coverage);
        Assert.Equal(PerformanceCoverageStatus.Limited, scope.Status);
        Assert.True(scope.RulesApplied);
    }

    [Fact]
    public void Collector_RealRule_CompleteZeroAndUnknownAreDistinguishable()
    {
        const string knownSource = """
            func add(a:int, b:int):int { return a + b }
            func run():int { return add(1, 2) }
            """;
        var knownReport = Collect(Analyze(knownSource));
        Assert.Empty(knownReport.Hints);
        Assert.True(knownReport.IsComplete);
        Assert.False(knownReport.HasUnknowns);
        Assert.True(Assert.Single(knownReport.Coverage).RulesApplied);
        const string ambiguousSource = """
            func pick(x:int):int { return x }
            func pick(x:string):string { return x }
            func ambiguous(v) { return pick(v) }
            """;
        var unknownReport = Collect(Analyze(ambiguousSource));
        var hint = Assert.Single(unknownReport.Hints);
        Assert.Equal(PerformanceReasonIds.Insufficient, hint.ReasonId);
        Assert.True(unknownReport.HasUnknowns);
        Assert.True(unknownReport.IsComplete);
        Assert.True(Assert.Single(unknownReport.Coverage).RulesApplied);
    }

    [Fact]
    public void NonIlTarget_ReturnsNoHints()
    {
        const string source = "func add(a:int, b:int):int { return a + b }";
        var analysis = Analyze(source);
        var hints = new IlPerformanceHintRule().Evaluate(
            new PerformanceHintContext(PerformanceDiagnosticTarget.Vm, analysis));
        Assert.Empty(hints);
    }
}
