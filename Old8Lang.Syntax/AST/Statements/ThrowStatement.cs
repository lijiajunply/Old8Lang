using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

public partial class ThrowStatement : OldStatement
{
    public ThrowStatement(LangExpression? expression, SourcePosition position = default)
        : this(expression, null, default, position)
    {
    }

    public ThrowStatement(
        LangExpression? expression,
        LangExpression? causeExpression,
        SourcePosition fromPosition,
        SourcePosition position = default)
        : base(position)
    {
        Expression = expression;
        CauseExpression = causeExpression;
        FromPosition = fromPosition;
    }

    /// <inheritdoc />
    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitThrowStatement(this);

    /// <summary>要抛出的表达式；为空表示裸重抛。</summary>
    public LangExpression? Expression { get; }

    /// <summary>from 后的显式原因表达式；为空表示未写 from。</summary>
    public LangExpression? CauseExpression { get; }

    /// <summary>from 关键字的位置。</summary>
    public SourcePosition FromPosition { get; }

    public bool IsBare => Expression is null;

    public bool HasExplicitCause => CauseExpression is not null;

    public override OldStatement? this[int index] => null;

    public override int Count => 0;

    public override string ToString()
    {
        if (Expression is null)
        {
            return "throw";
        }

        return CauseExpression is null
            ? $"throw {Expression}"
            : $"throw {Expression} from {CauseExpression}";
    }
}
