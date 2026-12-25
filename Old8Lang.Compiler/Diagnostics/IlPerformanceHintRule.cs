using Old8Lang.Semantic;

namespace Old8Lang.Compiler.Diagnostics;

/// <summary>
/// IL 目标的纯规则：只读取静态语义结果中的证据与候选，不编译、不执行、不写缓存。
/// 结论只描述静态证据能否确定接收者或唯一调用目标；缺少证据时报告信息不足。
/// </summary>
public sealed class IlPerformanceHintRule : IPerformanceHintRule
{
    public const string RuleId = "il-pure-rules";

    public string Id => RuleId;

    public IReadOnlyList<PerformanceHint> Evaluate(PerformanceHintContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Target != PerformanceDiagnosticTarget.Il) return [];
        var analysis = context.Analysis ?? throw new ArgumentNullException(nameof(context));

        if (analysis.Snapshot is null || !analysis.Snapshot.IsReady)
            return [FileUnknown(analysis, "file:il-rule-missing-snapshot", "缺少完整语义快照，无法判断 IL 性能提示")];
        if (!analysis.Snapshot.Project.TypeInference.Enabled)
            return
            [
                FileUnknown(
                    analysis,
                    "file:il-rule-inference-disabled",
                    analysis.TypeCheck.Level == TypeCheckLevel.Dynamic
                        ? "当前检查级别未提供类型证据"
                        : "类型推断未启用，缺少类型证据，无法判断 IL 性能提示")
            ];
        if (analysis.HasErrors) return [];

        var hints = new List<PerformanceHint>();
        foreach (var evidence in analysis.Evidence)
        {
            if (TryBuildReceiverHint(analysis, evidence) is { } receiverHint)
            {
                hints.Add(receiverHint);
                continue;
            }

            if (IsUnclassifiedUnknownCallEvidence(evidence))
                hints.Add(UnknownSiteHint(analysis, evidence));
        }

        return hints;
    }

    private static PerformanceHint? TryBuildReceiverHint(
        StaticSemanticResult analysis,
        StaticSemanticEvidence evidence)
    {
        if (evidence.Kind == "member")
        {
            if (evidence.EvidenceKind == TypeEvidenceKind.Unknown &&
                evidence.UnknownReason == SemanticUnknownReason.TargetTypeUnknown)
            {
                if (!TrySplitMemberName(evidence.Name, out var receiver, out var member)) return null;
                return ClassifyReceiver(analysis, evidence, receiver) == ReceiverEvidenceKind.UnknownOrDynamic
                    ? BuildReceiverUnknownHint(analysis, evidence, receiver, member)
                    : null;
            }

            if (evidence.EvidenceKind == TypeEvidenceKind.Unknown || !IsDynamicTypeName(evidence.TypeName))
                return null;
            // 已解析到声明成员的成员访问，其接收者类型不是未知；动态的只是成员类型。
            if (!string.IsNullOrWhiteSpace(evidence.DeclarationIdentity)) return null;
            if (!TrySplitMemberName(evidence.Name, out var dynamicReceiver, out var dynamicMember)) return null;
            return ClassifyReceiver(analysis, evidence, dynamicReceiver) switch
            {
                ReceiverEvidenceKind.UnknownOrDynamic => BuildReceiverUnknownHint(
                    analysis, evidence, dynamicReceiver, dynamicMember),
                ReceiverEvidenceKind.Unverified => UnknownSiteHint(analysis, evidence),
                _ => null
            };
        }

        // IL02（重载目标不唯一）按 P2 计划暂不启用：真实 IL 后端对多候选重载统一走运行时解析器，
        // 静态唯一候选不能证明会改变最终决策。歧义调用证据按 U01 降级，不做直接调用承诺。
        if (evidence.Kind != "call" ||
            evidence.EvidenceKind != TypeEvidenceKind.Unknown ||
            evidence.UnknownReason is not (SemanticUnknownReason.DynamicType or SemanticUnknownReason.TargetTypeUnknown) ||
            !TrySplitMemberName(evidence.Name, out var callReceiver, out var callMember))
        {
            return null;
        }

        return ClassifyReceiver(analysis, evidence, callReceiver) == ReceiverEvidenceKind.UnknownOrDynamic
            ? BuildReceiverUnknownHint(analysis, evidence, callReceiver, callMember)
            : null;
    }

    private static PerformanceHint BuildReceiverUnknownHint(
        StaticSemanticResult analysis,
        StaticSemanticEvidence evidence,
        string receiver,
        string member)
    {
        var receiverText = string.IsNullOrWhiteSpace(receiver) ? string.Empty : $" '{receiver}'";
        var detail = $"无法静态确定接收者{receiverText}的类型，无法判断成员 '{member}' 的 IL 性能提示";
        return new PerformanceHint(
            PerformanceDiagnosticTarget.Il,
            analysis.Uri,
            SpanOf(analysis, evidence),
            evidence.SymbolIdentity,
            PerformanceReasonIds.IlReceiverTypeUnknown,
            PerformanceHintEvidenceKind.Unknown,
            detail,
            "查看该值的声明或入口；仅在类型确实固定为单一类型时补充显式类型注解后复查",
            evidence.Kind);
    }

    private static ReceiverEvidenceKind ClassifyReceiver(
        StaticSemanticResult analysis,
        StaticSemanticEvidence useEvidence,
        string receiver)
    {
        var receiverEvidence = FindReceiverEvidence(analysis, useEvidence, receiver);
        if (receiverEvidence is null) return ReceiverEvidenceKind.Unverified;
        return receiverEvidence.EvidenceKind == TypeEvidenceKind.Unknown ||
               IsDynamicTypeName(receiverEvidence.TypeName)
            ? ReceiverEvidenceKind.UnknownOrDynamic
            : ReceiverEvidenceKind.Known;
    }

    private static StaticSemanticEvidence? FindReceiverEvidence(
        StaticSemanticResult analysis,
        StaticSemanticEvidence useEvidence,
        string receiver)
    {
        if (string.IsNullOrWhiteSpace(receiver)) return null;
        StaticSemanticEvidence? matched = null;
        foreach (var candidate in analysis.Evidence)
        {
            if (candidate.Kind != "identifier" ||
                !string.Equals(candidate.Uri, useEvidence.Uri, StringComparison.Ordinal) ||
                !string.Equals(candidate.Name, receiver, StringComparison.Ordinal))
            {
                continue;
            }

            var symbolMatched = IsSymbolIdentityMatch(useEvidence, candidate);
            if (!symbolMatched && !IsAdjacentReceiverOnSameLine(useEvidence, candidate)) continue;
            if (matched is null ||
                candidate.Column > matched.Column ||
                (candidate.Column == matched.Column && symbolMatched))
            {
                matched = candidate;
            }
        }

        return matched;
    }

    private static bool IsSymbolIdentityMatch(
        StaticSemanticEvidence useEvidence,
        StaticSemanticEvidence candidate)
    {
        if (string.IsNullOrWhiteSpace(useEvidence.SymbolIdentity)) return false;
        return string.Equals(useEvidence.SymbolIdentity, candidate.SymbolIdentity, StringComparison.Ordinal) ||
               string.Equals(useEvidence.SymbolIdentity, candidate.DeclarationIdentity, StringComparison.Ordinal);
    }

    private static bool IsAdjacentReceiverOnSameLine(
        StaticSemanticEvidence useEvidence,
        StaticSemanticEvidence candidate)
    {
        if (candidate.Line <= 0 || candidate.Line != useEvidence.Line) return false;
        if (candidate.Column < 0 || candidate.Column >= useEvidence.Column) return false;
        return candidate.Column + candidate.Name.Length == useEvidence.Column;
    }

    private static bool IsUnclassifiedUnknownCallEvidence(StaticSemanticEvidence evidence) =>
        evidence.EvidenceKind == TypeEvidenceKind.Unknown &&
        evidence.Kind is "call" or "member" or "call-result";

    private static bool IsDynamicTypeName(string? typeName) =>
        typeName is not null &&
        (typeName.Equals("dynamic", StringComparison.OrdinalIgnoreCase) ||
         typeName.Equals("any", StringComparison.OrdinalIgnoreCase) ||
         typeName.Equals("object", StringComparison.OrdinalIgnoreCase) ||
         typeName.Equals("obj", StringComparison.OrdinalIgnoreCase));

    private static bool TrySplitMemberName(string? name, out string receiver, out string member)
    {
        receiver = string.Empty;
        member = string.Empty;
        if (string.IsNullOrWhiteSpace(name)) return false;
        var dot = name.IndexOf('.');
        if (dot <= 0 || dot >= name.Length - 1) return false;
        receiver = name[..dot];
        member = name[(dot + 1)..];
        return true;
    }

    private static PerformanceHint UnknownSiteHint(
        StaticSemanticResult analysis,
        StaticSemanticEvidence evidence)
    {
        var subject = string.IsNullOrWhiteSpace(evidence.Name)
            ? "现有静态证据不足，无法判断该调用位置的 IL 性能提示"
            : $"调用或成员 '{evidence.Name}' 的静态证据不足，无法判断 IL 性能提示";
        return new PerformanceHint(
            PerformanceDiagnosticTarget.Il,
            analysis.Uri,
            SpanOf(analysis, evidence),
            evidence.SymbolIdentity,
            PerformanceReasonIds.Insufficient,
            PerformanceHintEvidenceKind.Unknown,
            subject,
            null,
            evidence.Kind);
    }

    private static PerformanceHint FileUnknown(StaticSemanticResult analysis, string subjectId, string detail) =>
        new(
            PerformanceDiagnosticTarget.Il,
            analysis.Uri,
            new SemanticSourceSpan(analysis.Uri, 1, 0, 1, 0),
            subjectId,
            PerformanceReasonIds.Insufficient,
            PerformanceHintEvidenceKind.Unknown,
            detail,
            null,
            "file");

    private static SemanticSourceSpan SpanOf(StaticSemanticResult analysis, StaticSemanticEvidence evidence)
    {
        var line = Math.Max(1, evidence.Line);
        return new SemanticSourceSpan(
            analysis.Uri,
            line,
            Math.Max(0, evidence.Column),
            Math.Max(line, evidence.EndLine),
            Math.Max(0, evidence.EndColumn));
    }

    private enum ReceiverEvidenceKind
    {
        UnknownOrDynamic,
        Known,
        Unverified
    }
}
