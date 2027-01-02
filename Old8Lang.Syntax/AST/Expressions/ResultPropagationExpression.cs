using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression;

/// <summary>赋值运算符 <c>&lt;-?</c> 的 Result 传播。</summary>
public sealed class ResultPropagationExpression(LangExpression operand, SourcePosition position = default)
    : LangExpression(position)
{
    public LangExpression Operand { get; } = operand;

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) =>
        visitor.VisitResultPropagationExpression(this);

    public override string ToString() => $"<-? {Operand}";
}

/// <summary>合成节点：校验待传播值必须是内置 Result 且错误类型与目标返回类型一致。</summary>
public sealed class ResultValidationExpression(
    LangExpression operand,
    string targetReturnType,
    SourcePosition position = default) : LangExpression(position)
{
    public LangExpression Operand { get; } = operand;
    public string TargetReturnType { get; } = targetReturnType;

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) =>
        visitor.VisitResultValidationExpression(this);

    public override string ToString() => $"__validate_result({Operand}, {TargetReturnType})";
}
