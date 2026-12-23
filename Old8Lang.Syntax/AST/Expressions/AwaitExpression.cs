using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression;

/// <summary>
/// await 表达式
/// 用于等待异步操作完成并获取结果
/// </summary>
public class AwaitExpression : LangExpression
{
    /// <inheritdoc />
    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitAwaitExpression(this);

    public readonly LangExpression Expression;

    /// <summary>
    /// 为 true 时等待过程不响应外围异步作用域取消，用于 <c>await using</c> 的必然清理。
    /// </summary>
    public bool IgnoreCancellation { get; init; }

    /// <summary>
    /// 构造函数
    /// </summary>
    public AwaitExpression(LangExpression expression, SourcePosition position = default)
        : base(position)
    {
        Expression = expression;
    }


}