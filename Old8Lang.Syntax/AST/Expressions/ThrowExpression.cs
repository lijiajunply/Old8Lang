using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression;

/// <summary>
/// 有值 throw 表达式：仅在受控表达式位置出现（?? 末项、三元分支、match/switch 结果）。
/// </summary>
/// <remarks>
/// 与 <see cref="Old8Lang.AST.Statement.ThrowStatement"/> 共享载荷与 from 原因语义，
/// 但作为表达式不产生正常值：求值时抛出，类型推断给出「无正常出口」标记。
/// </remarks>
public partial class ThrowExpression : LangExpression
{
    public ThrowExpression(
        LangExpression expression,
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
    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitThrowExpression(this);

    /// <summary>要抛出的表达式；表达式形式没有裸重抛。</summary>
    public LangExpression Expression { get; }

    /// <summary>from 后的显式原因表达式；为空表示未写 from。</summary>
    public LangExpression? CauseExpression { get; }

    /// <summary>from 关键字的位置。</summary>
    public SourcePosition FromPosition { get; }

    public bool HasExplicitCause => CauseExpression is not null;

    public override string ToString()
    {
        return CauseExpression is null
            ? $"throw {Expression}"
            : $"throw {Expression} from {CauseExpression}";
    }
}