using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression;

/// <summary>
/// 管道表达式：<c>input |&gt; F(args)</c> 降级为 <c>F(input, args)</c>，<c>input |&gt; F</c> 降级为 <c>F(input)</c>。
/// </summary>
/// <remarks>
/// 左侧先求值且只求值一次，随后才求值右侧调用目标与显式参数。
/// <see cref="Right"/> 在解析阶段限定为函数引用（标识符/点链）或调用表达式。
/// </remarks>
public sealed class PipelineExpression(
    LangExpression left,
    LangExpression right,
    SourcePosition position = default) : LangExpression(position)
{
    /// <summary>管道左侧表达式，作为降级调用的首个位置参数。</summary>
    public LangExpression Left { get; } = left;

    /// <summary>管道右侧：函数引用或调用表达式。</summary>
    public LangExpression Right { get; } = right;

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) =>
        visitor.VisitPipelineExpression(this);

    public override string ToString() => $"{Left} |> {Right}";
}
