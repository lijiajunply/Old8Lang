using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>
/// while 语句，可选在条件与循环体之间声明循环不变量子句。
/// </summary>
public class WhileStatement(
    LangExpression expression,
    OldStatement blockStatement,
    SourcePosition position = default,
    IReadOnlyList<ContractClauseSyntax>? invariants = null) : OldStatement(position)
{
    public LangExpression Condition => expression;
    public OldStatement Block => blockStatement;

    /// <summary>按源码顺序排列的循环不变量子句。</summary>
    public IReadOnlyList<ContractClauseSyntax> Invariants { get; } = invariants ?? [];

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitWhileStatement(this);

    public override OldStatement this[int index] => blockStatement[index] ?? throw new IndexOutOfRangeException();

    public override int Count => blockStatement.Count;

    public override string ToString()
    {
        var header = Invariants.Count == 0
            ? $"while {expression}"
            : $"while {expression}\n{string.Join("\n", Invariants.Select(clause => $"invariant {{ {clause.Text} }}"))}";
        return $"{header}\n{blockStatement}";
    }
}
