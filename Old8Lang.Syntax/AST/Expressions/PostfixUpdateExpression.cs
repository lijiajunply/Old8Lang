using Old8Lang.AST.Visitor;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Expression;

/// <summary>
/// 后缀自增/自减表达式：<c>i++</c>、<c>i--</c>。
/// </summary>
/// <remarks>
/// 该节点只用于「后缀自增/自减作为表达式」的形态（如 <c>r &lt;- i++ * 2</c>）：
/// 求值结果是变量的旧值，随后把变量写回为新值。
/// 语句形式 <c>i++</c> 仍由 <c>SetStatement</c> 表示，不经过本节点。
/// 操作数必须是变量（解析阶段已保证），且运行时必须是数值，否则抛 <c>INVALID_OPERATION_ERROR</c>。
/// </remarks>
/// <param name="target">被自增/自减的变量</param>
/// <param name="isIncrement">是否为自增（<c>++</c>）；否则为自减（<c>--</c>）</param>
/// <param name="position">源代码位置信息，用于错误报告</param>
public partial class PostfixUpdateExpression(LangId target, bool isIncrement, SourcePosition position = default)
    : LangExpression(position)
{
    /// <summary>被自增/自减的变量。</summary>
    public LangId Target { get; } = target;

    /// <summary>是否为自增；为 <c>false</c> 表示自减。</summary>
    public bool IsIncrement { get; } = isIncrement;

    /// <inheritdoc />
    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitPostfixUpdateExpression(this);

    /// <summary>运算符的字符串表示。</summary>
    public string OperatorText => IsIncrement ? "++" : "--";

    /// <inheritdoc />
    public override string ToString() => $"{Target}{OperatorText}";
}
