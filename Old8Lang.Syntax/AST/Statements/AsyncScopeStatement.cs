using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>结构化并发块 <c>async scope { ... }</c>：等待块内直接发起的语言异步调用，失败时请求取消并等待收束。</summary>
public sealed class AsyncScopeStatement(BlockStatement block, SourcePosition position = default) : OldStatement(position)
{
    public BlockStatement Block { get; } = block;

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitAsyncScopeStatement(this);

    public override OldStatement this[int index] => Block[index] ?? throw new IndexOutOfRangeException();
    public override int Count => Block.Count;

    public override string ToString() => $"async scope\n{Block}";
}
