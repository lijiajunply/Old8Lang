using Old8Lang.AST;
using Old8Lang.AST.Statement;

namespace Old8Lang.Execution;

/// <summary>
/// 判断一个函数体（类方法、lambda、普通函数）内是否出现 <c>defer</c>。
/// </summary>
/// <remarks>
/// <c>defer</c> 属于函数作用域，只有函数出口需要执行延迟动作栈。后端据此决定是否
/// 把方法体包进 try/finally；没有 defer 的方法保持原样，不额外引入受保护区域。
/// 嵌套的函数/类声明属于它们自己的作用域，不向上传播。
/// </remarks>
public static class DeferStatementScanner
{
    /// <summary>语句（含嵌套块，不含嵌套函数/类声明）内是否包含 defer 语句。</summary>
    public static bool ContainsDefer(OldStatement? statement)
    {
        switch (statement)
        {
            case null:
            case FuncInit:
            case AsyncFuncInit:
            case ClassInit:
                return false;
            case DeferStatement:
                return true;
            case BlockStatement block:
                for (var i = 0; i < block.Count; i++)
                {
                    if (ContainsDefer(block[i])) return true;
                }

                return false;
            case IfStatement ifStmt:
                foreach (var child in ifStmt.Children)
                {
                    if (ContainsDefer(child.Block)) return true;
                }

                return ContainsDefer(ifStmt.ElseBlock);
            case WhileStatement whileStmt:
                return ContainsDefer(whileStmt.Block);
            case ForStatement forStmt:
                return ContainsDefer(forStmt.Block);
            case ForInStatement forInStmt:
                return ContainsDefer(forInStmt.Body);
            case AsyncForInStatement asyncForInStmt:
                return ContainsDefer(asyncForInStmt.Body);
            case SwitchStatement switchStmt:
                foreach (var caseStmt in switchStmt.SwitchCaseList)
                {
                    if (ContainsDefer(caseStmt.BlockStatement)) return true;
                }

                return ContainsDefer(switchStmt.DefaultBlockStatement);
            case CaseStatement caseStmt:
                return ContainsDefer(caseStmt.BlockStatement);
            case SelectStatement selectStmt:
                foreach (var selectCase in selectStmt.Cases)
                {
                    if (ContainsDefer(selectCase.BlockStatement)) return true;
                }

                return ContainsDefer(selectStmt.DefaultCase);
            case TryStatement tryStmt:
                if (ContainsDefer(tryStmt.TryBlock)) return true;
                foreach (var (_, _, _, catchBlock) in tryStmt.CatchBlocks)
                {
                    if (ContainsDefer(catchBlock)) return true;
                }

                return ContainsDefer(tryStmt.FinallyBlock);
            case UsingStatement usingStmt:
                return ContainsDefer(usingStmt.BlockStatement);
            default:
                for (var i = 0; i < statement.Count; i++)
                {
                    if (ContainsDefer(statement[i])) return true;
                }

                return false;
        }
    }
}
