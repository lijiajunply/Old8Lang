namespace Old8Lang.Error;

/// <summary>
/// 规约声明绑定失败（非法结构、未绑定名字、不支持的操作或不支持的声明组合）。
/// </summary>
public class ContractDeclarationError : SemanticError
{
    /// <summary>错误码。</summary>
    public new const string ErrorCode = "CONTRACT_DECLARATION_ERROR";

    /// <summary>构造规约声明绑定错误。</summary>
    public ContractDeclarationError(SourcePosition position, string message)
        : base(position, ErrorCode, message, "请检查 requires/ensures/invariant 子句结构、名字绑定与允许的表达式操作")
    {
    }
}

/// <summary>
/// 函数规约 / 类型不变量违例的公共基类。
/// </summary>
public abstract class ContractViolationError : RuntimeError
{
    /// <summary>失败子句所属函数或类型的限定名。</summary>
    public string ContractOwner { get; }

    /// <summary>失败子句序号（1 起始）。</summary>
    public int ClauseIndex { get; }

    /// <summary>失败子句的谓词文本。</summary>
    public string ClauseText { get; }

    /// <summary>可获得的调用位置；未知时为 null。</summary>
    public SourcePosition? CallPosition { get; }

    protected ContractViolationError(
        string errorCode,
        SourcePosition clausePosition,
        string contractOwner,
        int clauseIndex,
        string clauseText,
        string message,
        SourcePosition? callPosition = null,
        string? detail = null)
        : base(
            clausePosition,
            errorCode,
            BuildMessage(contractOwner, clauseIndex, clauseText,
                detail is null ? message : $"{message}；{detail}", callPosition),
            "请检查调用实参是否满足 requires 声明的约束，或函数返回值是否满足 ensures / invariant 约束")
    {
        ContractOwner = contractOwner;
        ClauseIndex = clauseIndex;
        ClauseText = clauseText;
        CallPosition = callPosition;
    }

    private static string BuildMessage(
        string contractOwner,
        int clauseIndex,
        string clauseText,
        string message,
        SourcePosition? callPosition)
    {
        var builder = $"函数/类型 '{contractOwner}' 第 {clauseIndex} 条契约失败（{message}）：{clauseText}";
        if (callPosition is { Line: > 0 } call)
        {
            builder += $"；调用位置 {call}";
        }

        return builder;
    }
}

/// <summary>
/// 前置条件失败：错误码 PRECONDITION_ERROR。
/// </summary>
public class PreconditionError : ContractViolationError
{
    /// <summary>错误码。</summary>
    public new const string ErrorCode = "PRECONDITION_ERROR";

    /// <summary>构造前置条件失败错误。</summary>
    public PreconditionError(
        SourcePosition clausePosition,
        string functionName,
        int clauseIndex,
        string clauseText,
        SourcePosition? callPosition = null,
        string? detail = null)
        : base(ErrorCode, clausePosition, functionName, clauseIndex, clauseText, "requires 前置条件", callPosition, detail)
    {
    }
}

/// <summary>
/// 后置条件失败：错误码 POSTCONDITION_ERROR。
/// </summary>
public class PostconditionError : ContractViolationError
{
    /// <summary>错误码。</summary>
    public new const string ErrorCode = "POSTCONDITION_ERROR";

    /// <summary>构造后置条件失败错误。</summary>
    public PostconditionError(
        SourcePosition clausePosition,
        string functionName,
        int clauseIndex,
        string clauseText,
        SourcePosition? callPosition = null,
        string? detail = null)
        : base(ErrorCode, clausePosition, functionName, clauseIndex, clauseText, "ensures 后置条件", callPosition, detail)
    {
    }
}

/// <summary>
/// 类型不变量失败：错误码 INVARIANT_ERROR。
/// </summary>
public class InvariantError : ContractViolationError
{
    /// <summary>错误码。</summary>
    public new const string ErrorCode = "INVARIANT_ERROR";

    /// <summary>构造类型不变量失败错误。</summary>
    public InvariantError(
        SourcePosition clausePosition,
        string className,
        int clauseIndex,
        string clauseText,
        SourcePosition? callPosition = null,
        string? detail = null)
        : base(ErrorCode, clausePosition, className, clauseIndex, clauseText, "invariant 类型不变量", callPosition, detail)
    {
    }
}
