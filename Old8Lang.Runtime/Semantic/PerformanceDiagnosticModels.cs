namespace Old8Lang.Semantic;

/// <summary>
/// 性能提示的首版目标后端。只接受需要静态性能提示的显式目标。
/// </summary>
public enum PerformanceDiagnosticTarget
{
    Il,
    Vm
}

/// <summary>
/// 性能提示所依据的证据类别。未知提示只能描述信息不足，不得推断具体优化结论。
/// </summary>
public enum PerformanceHintEvidenceKind
{
    Unknown,
    Inference,
    Declaration,
    BackendRule
}

/// <summary>
/// 首版性能提示原因编号。Runtime 只提供稳定编号，不实现具体后端判定规则。
/// </summary>
public static class PerformanceReasonIds
{
    public const string IlReceiverTypeUnknown = "IL01";
    public const string IlCallTargetAmbiguous = "IL02";
    public const string VmAsyncUnsupported = "VM01";
    public const string VmGeneratorUnsupported = "VM02";
    public const string Insufficient = "U01";
}

/// <summary>
/// 单条性能提示的只读结构。没有足够依据时使用 U01 与 Unknown 证据。
/// </summary>
public sealed record PerformanceHint(
    PerformanceDiagnosticTarget Target,
    string Uri,
    SemanticSourceSpan Range,
    string? SubjectId,
    string ReasonId,
    PerformanceHintEvidenceKind EvidenceKind,
    string Detail,
    string? Advice = null,
    string? NodeKind = null);

/// <summary>
/// 文件级覆盖状态。没有提示时必须依靠这里区分“已分析且无发现”和“无法判断”。
/// </summary>
public enum PerformanceCoverageStatus
{
    Complete,
    Limited,
    NotAnalyzed
}

/// <summary>
/// 文件级覆盖范围。Detail 说明限制原因或已完整分析的范围。
/// </summary>
public sealed record PerformanceCoverageScope(
    string Uri,
    PerformanceCoverageStatus Status,
    string Detail,
    bool RulesApplied)
{
    public bool IsComplete => Status == PerformanceCoverageStatus.Complete;
}

/// <summary>
/// 性能提示输出快照。结果只依赖输入集合的内容，不依赖文件顺序或当前时间。
/// </summary>
public sealed record PerformanceDiagnosticReport(
    PerformanceDiagnosticTarget Target,
    bool Collected,
    IReadOnlyList<PerformanceHint> Hints,
    IReadOnlyList<PerformanceCoverageScope> Coverage)
{
    public bool IsComplete => Collected && Coverage.Count > 0 && Coverage.All(scope => scope.IsComplete);

    public bool HasUnknowns => Hints.Any(hint => string.Equals(hint.ReasonId, PerformanceReasonIds.Insufficient, StringComparison.Ordinal));
}

/// <summary>
/// 函数声明的只读结构事实。只记录可由语法直接证明的信息（异步标记与是否含 yield），
/// 不表示后端一定能编译，也不包含闭包、异常表或指令预算等后端细节。
/// </summary>
public sealed record StaticFunctionAnalysisFact(
    string Uri,
    string Name,
    int Line,
    int Column,
    int EndLine,
    int EndColumn,
    string? SymbolIdentity,
    bool IsAsync,
    bool IsGenerator,
    string? Owner = null);

/// <summary>
/// 传给纯判定规则的只读上下文。规则只能读取现有静态结果，不得执行脚本或写缓存。
/// </summary>
public sealed record PerformanceHintContext(
    PerformanceDiagnosticTarget Target,
    StaticSemanticResult Analysis);

/// <summary>
/// 纯判定规则接口。Compiler/VirtualMachine 的真实规则在后续阶段实现，首版测试使用替身。
/// </summary>
public interface IPerformanceHintRule
{
    string Id { get; }

    IReadOnlyList<PerformanceHint> Evaluate(PerformanceHintContext context);
}

/// <summary>
/// 一次按需收集请求。Enabled 默认关闭，只有显式启用才会调用规则或读取分析结果。
/// </summary>
public sealed record PerformanceDiagnosticRequest(
    PerformanceDiagnosticTarget Target,
    IReadOnlyList<StaticSemanticResult> Files,
    bool Enabled = false,
    IReadOnlyList<IPerformanceHintRule>? Rules = null);
