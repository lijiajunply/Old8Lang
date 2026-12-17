using Old8Lang.AST.Expression;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>
/// try 语句，用于异常处理。
/// </summary>
/// <param name="tryBlock">try块中的语句</param>
/// <param name="catchClauses">catch 子句列表</param>
/// <param name="elseBlock">try 正常完成时执行的 else 块</param>
/// <param name="finallyBlock">finally块中的语句</param>
/// <param name="position">位置信息</param>
public partial class TryStatement(
    BlockStatement tryBlock,
    List<CatchClause> catchClauses,
    BlockStatement? elseBlock = null,
    BlockStatement? finallyBlock = null,
    SourcePosition position = default) : OldStatement(position)
{
    /// <summary>
    /// 获取 try 块
    /// </summary>
    public BlockStatement TryBlock => tryBlock;

    /// <summary>
    /// 获取 catch 子句列表
    /// </summary>
    public IReadOnlyList<CatchClause> CatchClauses => catchClauses;

    /// <summary>
    /// 获取 try 正常完成时执行的 else 块
    /// </summary>
    public BlockStatement? ElseBlock => elseBlock;

    /// <summary>
    /// 获取 finally 块
    /// </summary>
    public BlockStatement? FinallyBlock => finallyBlock;

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitTryStatement(this);

    public override OldStatement this[int index]
    {
        get
        {
            // 返回 try 块、catch 块、else 块、finally 块
            // 顺序：try块(0), catch块(1...N), else块, finally块(最后)
            if (index == 0)
            {
                return tryBlock;
            }

            // catch 块
            int catchCount = catchClauses.Count;
            if (index <= catchCount)
            {
                return catchClauses[index - 1].Body;
            }

            // else 块
            if (index == catchCount + 1 && elseBlock is not null)
            {
                return elseBlock;
            }

            // finally 块
            var finallyIndex = catchCount + (elseBlock is null ? 1 : 2);
            if (index == finallyIndex && finallyBlock is not null)
            {
                return finallyBlock;
            }

            // 超出范围，返回空语句
            return new BlockStatement(new List<OldStatement>());
        }
    }

    public override int Count
    {
        get
        {
            int count = 1; // try 块
            count += catchClauses.Count; // catch 块
            if (elseBlock is not null)
            {
                count++; // else 块
            }

            if (finallyBlock is not null)
            {
                count++; // finally 块
            }

            return count;
        }
    }
}
