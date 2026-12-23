using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression;

/// <summary>字典推导式的一层循环子句：模式绑定、来源与可选守卫。</summary>
public sealed class DictionaryComprehensionClause(
    StructuralPattern pattern,
    LangExpression iterable,
    LangExpression? condition,
    SourcePosition position = default)
{
    public StructuralPattern Pattern { get; } = pattern;
    public LangExpression Iterable { get; } = iterable;
    public LangExpression? Condition { get; } = condition;
    public SourcePosition Position { get; } = position;
}

/// <summary>字典推导式 <c>{键: 值 for 模式 in 来源 if 条件}</c>，按左侧嵌套顺序立即求值。</summary>
public sealed class DictionaryComprehensionExpression(
    LangExpression key,
    LangExpression value,
    IReadOnlyList<DictionaryComprehensionClause> clauses,
    SourcePosition position = default) : LangExpression(position)
{
    public LangExpression Key { get; } = key;
    public LangExpression Value { get; } = value;
    public IReadOnlyList<DictionaryComprehensionClause> Clauses { get; } = [.. clauses];

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) =>
        visitor.VisitDictionaryComprehensionExpression(this);

    public override string ToString()
    {
        var clauses = string.Join(" ", Clauses.Select(clause =>
            $"for {clause.Pattern} in {clause.Iterable}{(clause.Condition is null ? "" : $" if {clause.Condition}")}"));
        return $"{{{Key}: {Value} {clauses}}}";
    }
}
