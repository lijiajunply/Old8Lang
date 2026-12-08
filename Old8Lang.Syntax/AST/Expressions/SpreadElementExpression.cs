using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression;

/// <summary>集合字面量中的展开元素 <c>...expr</c>，仅在数组/列表构造中被消费。</summary>
public sealed class SpreadElementExpression(LangExpression expression, SourcePosition position = default)
    : LangExpression(position)
{
    public LangExpression Expression { get; } = expression;

    /// <inheritdoc />
    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitSpreadElementExpression(this);

    /// <inheritdoc />
    public override string ToString() => $"...{Expression}";
}
