using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression;

/// <summary>record 非破坏性复制：target with { name &lt;- value, ... }。</summary>
public sealed class WithExpression(
    LangExpression target,
    IReadOnlyList<WithUpdate> updates,
    SourcePosition position = default) : LangExpression(position)
{
    public LangExpression Target { get; } = target;
    public IReadOnlyList<WithUpdate> Updates { get; } = updates.ToArray();
    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitWithExpression(this);
    public override string ToString() => $"{Target} with {{ {string.Join(", ", Updates.Select(u => $"{u.Name} <- {u.Value}"))} }}";
}

public sealed record WithUpdate(string Name, LangExpression Value, SourcePosition Position);
