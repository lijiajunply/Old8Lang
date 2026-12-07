using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>
/// 惰性推导式：<c>(projection for id in source [if condition] ...)</c>。
/// 外层来源在创建时求值一次，读取/过滤/投影在消费时执行。
/// </summary>
public sealed class LazyComprehension(
    LangExpression expression,
    LangId variable,
    LangExpression iterable,
    LangExpression? condition = null,
    List<LazyComprehension>? nestedLoops = null,
    SourcePosition position = default) : LangExpression(position)
{
    /// <summary>投影表达式（最外层节点的为准）。</summary>
    public LangExpression Expression { get; } = expression;

    /// <summary>当前层遍历变量。</summary>
    public LangId Variable { get; } = variable;

    /// <summary>当前层来源表达式；第 2 层起按外层迭代求值。</summary>
    public LangExpression Iterable { get; } = iterable;

    /// <summary>当前层筛选条件（可选，多个 if 已合并为 and）。</summary>
    public LangExpression? Condition { get; } = condition;

    /// <summary>内层循环。</summary>
    public List<LazyComprehension>? NestedLoops { get; } = nestedLoops;

    /// <summary>按外层到内层展开所有循环层。</summary>
    public List<LazyComprehension> Flatten()
    {
        var loops = new List<LazyComprehension>();
        AppendLoops(this, loops);
        return loops;
    }

    private static void AppendLoops(LazyComprehension node, List<LazyComprehension> loops)
    {
        loops.Add(node);
        if (node.NestedLoops is null) return;
        foreach (var nested in node.NestedLoops)
        {
            AppendLoops(nested, loops);
        }
    }

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) =>
        visitor.VisitLazyComprehension(this);

    public override string ToString()
    {
        var nested = NestedLoops is { Count: > 0 }
            ? " " + string.Join(" ", NestedLoops.Select(loop => loop.ToString()))
            : "";
        var condition = Condition is not null ? $" if {Condition}" : "";
        return $"({Expression} for {Variable} in {Iterable}{condition}{nested})";
    }
}
