using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression;

/// <summary>nameof 名称查询表达式：只携带源码符号链，不求值目标。</summary>
public sealed class NameOfExpression(IReadOnlyList<LangId> segments, SourcePosition position = default)
    : LangExpression(position)
{
    public IReadOnlyList<LangId> Segments { get; } = segments;

    public string LastName => Segments[^1].IdName;

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitNameOfExpression(this);

    public override string ToString() => $"nameof({string.Join(".", Segments.Select(s => s.IdName))})";
}
