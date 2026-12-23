using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression;

/// <summary>编译期计算前缀 <c>comptime expr</c>：右侧表达式折叠为常量，不求值用户副作用。</summary>
public sealed class ComptimeExpression(LangExpression expression, SourcePosition position = default)
    : LangExpression(position)
{
    public LangExpression Expression { get; } = expression;

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitComptimeExpression(this);

    public override string ToString() => $"comptime {Expression}";
}
