using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression;

/// <summary>合成节点：验证资源非空且具备零参 DisposeAsync 协议。</summary>
public sealed class AwaitUsingValidateExpression(LangExpression operand, SourcePosition position = default)
    : LangExpression(position)
{
    public LangExpression Operand { get; } = operand;
    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitAwaitUsingValidateExpression(this);
    public override string ToString() => $"__await_using_validate({Operand})";
}

/// <summary>合成节点：主体与释放同时失败时构造主体在前的 AggregateError。</summary>
public sealed class AwaitUsingCombineExpression(
    LangExpression bodyError,
    LangExpression cleanupError,
    SourcePosition position = default) : LangExpression(position)
{
    public LangExpression BodyError { get; } = bodyError;
    public LangExpression CleanupError { get; } = cleanupError;
    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitAwaitUsingCombineExpression(this);
    public override string ToString() => $"__await_using_combine({BodyError}, {CleanupError})";
}

/// <summary>合成节点：按捕获值原本的异常类型重新抛出。</summary>
public sealed class AwaitUsingRethrowExpression(LangExpression errorValue, SourcePosition position = default)
    : LangExpression(position)
{
    public LangExpression ErrorValue { get; } = errorValue;
    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitAwaitUsingRethrowExpression(this);
    public override string ToString() => $"__await_using_rethrow({ErrorValue})";
}
