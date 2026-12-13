using Old8Lang.AST.Visitor;


namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>
/// Match / Switch 表达式节点
/// 语法: switch value { case pattern -> expression ... } 或 match value { case pattern -> expression ... }
/// </summary>
public partial class MatchExpression(
    LangExpression matchExpression,
    List<MatchCase> matchCases,
    SourcePosition position = default,
    bool isSwitchSyntax = false)
    : LangExpression(position)
{
    /// <summary>
    /// 被匹配的表达式
    /// </summary>
    public LangExpression MatchValue { get; } = matchExpression;

    /// <summary>
    /// case 分支列表
    /// </summary>
    public List<MatchCase> Cases { get; } = matchCases;

    /// <summary>
    /// 是否使用 switch 关键字书写（纯语法元数据，语义与 match 完全等价）
    /// </summary>
    public bool IsSwitchSyntax { get; } = isSwitchSyntax;

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitMatchExpression(this);

    public override string ToString()
    {
        var keyword = IsSwitchSyntax ? "switch" : "match";
        return $"{keyword} {MatchValue} {{ {Cases.Count} cases }}";
    }
}
