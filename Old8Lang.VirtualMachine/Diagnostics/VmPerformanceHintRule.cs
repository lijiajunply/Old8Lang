using Old8Lang.Semantic;

namespace Old8Lang.Bytecode.VM.Diagnostics;

/// <summary>
/// VM 目标的纯规则：只读取静态结果中的函数结构事实，不编译、不执行、不写缓存。
/// 只报告 VM 后端共享判定明确排除的结构（异步函数、生成器）；普通函数是否晋级不做承诺。
/// 这些限制与 Off、Eager、Adaptive 策略无关：任何策略都没有编译此类函数的路径。
/// </summary>
public sealed class VmPerformanceHintRule : IPerformanceHintRule
{
    public const string RuleId = "vm-pure-rules";

    public string Id => RuleId;

    public IReadOnlyList<PerformanceHint> Evaluate(PerformanceHintContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Target != PerformanceDiagnosticTarget.Vm) return [];
        var analysis = context.Analysis ?? throw new ArgumentNullException(nameof(context));

        if (analysis.Snapshot is null || !analysis.Snapshot.IsReady)
            return [FileUnknown(analysis, "file:vm-rule-missing-snapshot", "缺少完整语义快照，无法判断 VM 性能提示")];
        if (analysis.HasErrors) return [];
        if (analysis.FunctionFacts is null)
            return [FileUnknown(analysis, "file:vm-rule-missing-function-facts", "缺少函数结构事实，无法判断 VM 性能提示")];

        var hints = new List<PerformanceHint>();
        foreach (var fact in analysis.FunctionFacts)
        {
            if (fact.IsAsync && fact.IsGenerator)
            {
                hints.Add(BuildHint(
                    analysis,
                    fact,
                    PerformanceReasonIds.VmGeneratorUnsupported,
                    "当前 VM 不编译此异步生成器：异步函数（VM01）与生成器（VM02）结构均被排除",
                    "异步与生成器行为仍然有效，无需改写代码。"));
                continue;
            }

            if (fact.IsAsync)
            {
                hints.Add(BuildHint(
                    analysis,
                    fact,
                    PerformanceReasonIds.VmAsyncUnsupported,
                    "当前 VM 不编译此异步函数",
                    "异步行为仍然有效，无需改写代码。"));
                continue;
            }

            if (fact.IsGenerator)
            {
                hints.Add(BuildHint(
                    analysis,
                    fact,
                    PerformanceReasonIds.VmGeneratorUnsupported,
                    "当前 VM 不编译此生成器",
                    "生成器行为仍然有效，无需改写代码。"));
            }
        }

        return hints;
    }

    private static PerformanceHint BuildHint(
        StaticSemanticResult analysis,
        StaticFunctionAnalysisFact fact,
        string reasonId,
        string detail,
        string advice)
    {
        var line = Math.Max(1, fact.Line);
        var range = new SemanticSourceSpan(
            analysis.Uri,
            line,
            Math.Max(0, fact.Column),
            Math.Max(line, fact.EndLine),
            Math.Max(0, fact.EndColumn));
        return new PerformanceHint(
            PerformanceDiagnosticTarget.Vm,
            analysis.Uri,
            range,
            fact.SymbolIdentity,
            reasonId,
            PerformanceHintEvidenceKind.BackendRule,
            detail,
            advice,
            "function");
    }

    private static PerformanceHint FileUnknown(StaticSemanticResult analysis, string subjectId, string detail) =>
        new(
            PerformanceDiagnosticTarget.Vm,
            analysis.Uri,
            new SemanticSourceSpan(analysis.Uri, 1, 0, 1, 0),
            subjectId,
            PerformanceReasonIds.Insufficient,
            PerformanceHintEvidenceKind.Unknown,
            detail,
            null,
            "file");
}
