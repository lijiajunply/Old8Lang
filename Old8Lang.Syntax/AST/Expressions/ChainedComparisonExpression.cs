using Old8Lang.AST.Visitor;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Expression;

/// <summary>同方向有序比较链 <c>a &lt; b &lt;= c</c>：中间操作数只求值一次，失败立即短路。</summary>
public sealed class ChainedComparisonExpression(
    IReadOnlyList<LangExpression> operands,
    IReadOnlyList<LangTokenType> operators,
    IReadOnlyList<SourcePosition> operatorPositions,
    SourcePosition position = default) : LangExpression(position)
{
    /// <summary>按源码顺序排列的操作数，数量为运算符数 + 1。</summary>
    public IReadOnlyList<LangExpression> Operands { get; } = [.. operands];

    /// <summary>每对操作数之间的有序比较运算符。</summary>
    public IReadOnlyList<LangTokenType> Operators { get; } = [.. operators];

    /// <summary>每个比较运算符的源码位置。</summary>
    public IReadOnlyList<SourcePosition> OperatorPositions { get; } = [.. operatorPositions];

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitChainedComparisonExpression(this);

    public override string ToString()
    {
        var text = Operands[0].ToString() ?? string.Empty;
        for (var index = 0; index < Operators.Count; index++)
            text += $" {OperatorText(Operators[index])} {Operands[index + 1]}";
        return text;
    }

    internal static string OperatorText(LangTokenType tokenType) => tokenType switch
    {
        LangTokenType.LessThan => "<",
        LangTokenType.LessThanEquals => "<=",
        LangTokenType.GreaterThan => ">",
        LangTokenType.GreaterThanEquals => ">=",
        _ => tokenType.ToString()
    };
}
