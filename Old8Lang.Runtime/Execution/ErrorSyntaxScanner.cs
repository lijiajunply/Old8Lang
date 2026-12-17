using Old8Lang.AST;
using Old8Lang.AST.Statement;

namespace Old8Lang.Execution;

/// <summary>
/// 异常语法扫描：在编译期为每个函数/编译单元决定是否需要完整的异常捕获信息。
/// </summary>
/// <remarks>
/// 遍历约定与 <see cref="DeferStatementScanner"/> 一致：进入语句的嵌套块与循环，但不进入
/// 嵌套函数/类声明（它们是独立的函数作用域或编译单元）。部分声明节点的子索引返回自身
/// （如 <c>ExternStatement</c>），因此按引用去重，防止无界递归。
/// </remarks>
public static class ErrorSyntaxScanner
{
    /// <summary>
    /// 函数体内是否出现 <c>try</c> 或 <c>throw</c>（不含嵌套函数/类声明）。
    /// </summary>
    /// <remarks>
    /// IL 后端据此决定函数入口是否登记语言调用帧：纯计算函数保持旧的无分配入口，
    /// 含异常语法的函数保留完整的位置与调用栈信息。
    /// </remarks>
    public static bool ContainsTryOrThrow(OldStatement? statement)
        => ContainsTryOrThrow(statement, new HashSet<OldStatement>(ReferenceEqualityComparer.Instance));

    private static bool ContainsTryOrThrow(OldStatement? statement, HashSet<OldStatement> visited)
    {
        switch (statement)
        {
            case null:
            case FuncInit:
            case AsyncFuncInit:
            case ClassInit:
                return false;
            case TryStatement:
            case ThrowStatement:
                return true;
            case BlockStatement block:
                // 表达式位置的 throw（?? 末项/三元分支/match 结果）由解析期标记：
                // 语句遍历无法到达表达式节点，须在块标志上判定。
                if (block.HasThrowExpression) return true;
                for (var i = 0; i < block.Count; i++)
                {
                    if (ContainsTryOrThrow(block[i], visited)) return true;
                }

                return false;
            case IfStatement ifStmt:
                foreach (var child in ifStmt.Children)
                {
                    if (ContainsTryOrThrow(child.Block, visited)) return true;
                }

                return ContainsTryOrThrow(ifStmt.ElseBlock, visited);
            case WhileStatement whileStmt:
                return ContainsTryOrThrow(whileStmt.Block, visited);
            case ForStatement forStmt:
                return ContainsTryOrThrow(forStmt.Block, visited);
            case ForInStatement forInStmt:
                return ContainsTryOrThrow(forInStmt.Body, visited);
            case AsyncForInStatement asyncForInStmt:
                return ContainsTryOrThrow(asyncForInStmt.Body, visited);
            case SwitchStatement switchStmt:
                foreach (var caseStmt in switchStmt.SwitchCaseList)
                {
                    if (ContainsTryOrThrow(caseStmt.BlockStatement, visited)) return true;
                }

                return ContainsTryOrThrow(switchStmt.DefaultBlockStatement, visited);
            case CaseStatement caseStmt:
                return ContainsTryOrThrow(caseStmt.BlockStatement, visited);
            case SelectStatement selectStmt:
                foreach (var selectCase in selectStmt.Cases)
                {
                    if (ContainsTryOrThrow(selectCase.BlockStatement, visited)) return true;
                }

                return ContainsTryOrThrow(selectStmt.DefaultCase, visited);
            case UsingStatement usingStmt:
                return ContainsTryOrThrow(usingStmt.BlockStatement, visited);
            default:
                if (!visited.Add(statement)) return false;
                for (var i = 0; i < statement.Count; i++)
                {
                    if (ContainsTryOrThrow(statement[i], visited)) return true;
                }

                return false;
        }
    }

    /// <summary>
    /// 一段语句块（顶层单元或单个函数体）是否需要完整的 VM 异常捕获信息（throw 位置、捕获记录、处理器链）。
    /// </summary>
    /// <remarks>
    /// 只有同时满足下列条件的块才走无捕获快路径（不发射 <c>__error_*</c> 原生调用）：
    /// <list type="bullet">
    /// <item>没有过滤器（过滤器拒绝/失败依赖处理器记录与异常区间）。</item>
    /// <item>没有命名 catch 绑定（命名绑定依赖处理器记录暴露 <c>.Message/.Frames</c> 等成员）。</item>
    /// <item>catch 处理体内没有 <c>throw</c>（隐式链与裸重抛依赖活动处理器节点）。</item>
    /// <item>单元内没有裸 <c>throw</c> 与 <c>throw ... from ...</c>（前者依赖处理器节点，后者依赖待抛记录的 cause 链接）。</item>
    /// </list>
    /// 其余情况的块保持原有完整捕获路径。
    /// <para>
    /// 函数/类体与 lambda 体不在此扫描范围内：它们各自通过函数体编译入口按自身块重新扫描
    /// （lambda 可以出现在任意表达式里，表达式层遍历由编译入口按函数体天然覆盖）。
    /// </para>
    /// </remarks>
    public static bool NeedsVmErrorCapture(BlockStatement ast)
        => NeedsVmErrorCapture((OldStatement)ast, new HashSet<OldStatement>(ReferenceEqualityComparer.Instance));

    private static bool NeedsVmErrorCapture(OldStatement? statement, HashSet<OldStatement> visited)
    {
        switch (statement)
        {
            case null:
            case FuncInit:
            case AsyncFuncInit:
            case ClassInit:
                // 函数/类体是独立的编译块，编译入口会按各自块开关捕获，不污染外层单元。
                return false;
            case ThrowStatement throwStmt:
                return throwStmt.IsBare || throwStmt.HasExplicitCause;
            case TryStatement tryStmt:
            {
                foreach (var clause in tryStmt.CatchClauses)
                {
                    if (clause.Filter != null || clause.BindingKind == CatchBindingKind.Named)
                        return true;
                    // catch 体内出现 throw：需要活动处理器记录做隐式链/裸重抛
                    if (ContainsThrowStatement(clause.Body))
                        return true;
                }

                if (NeedsVmErrorCapture(tryStmt.TryBlock, visited) ||
                    NeedsVmErrorCapture(tryStmt.ElseBlock, visited) ||
                    NeedsVmErrorCapture(tryStmt.FinallyBlock, visited))
                    return true;

                foreach (var clause in tryStmt.CatchClauses)
                {
                    if (NeedsVmErrorCapture(clause.Body, visited)) return true;
                }

                return false;
            }
            case BlockStatement block:
                // 表达式位置的 throw 与 throw 语句同规则：带显式原因需要待抛记录做 cause 链接。
                if (block.HasExplicitCauseThrowExpression) return true;
                for (var i = 0; i < block.Count; i++)
                {
                    if (NeedsVmErrorCapture(block[i], visited)) return true;
                }

                return false;
            case IfStatement ifStmt:
                foreach (var child in ifStmt.Children)
                {
                    if (NeedsVmErrorCapture(child.Block, visited)) return true;
                }

                return NeedsVmErrorCapture(ifStmt.ElseBlock, visited);
            case WhileStatement whileStmt:
                return NeedsVmErrorCapture(whileStmt.Block, visited);
            case ForStatement forStmt:
                return NeedsVmErrorCapture(forStmt.Block, visited);
            case ForInStatement forInStmt:
                return NeedsVmErrorCapture(forInStmt.Body, visited);
            case AsyncForInStatement asyncForInStmt:
                return NeedsVmErrorCapture(asyncForInStmt.Body, visited);
            case SwitchStatement switchStmt:
                foreach (var caseStmt in switchStmt.SwitchCaseList)
                {
                    if (NeedsVmErrorCapture(caseStmt.BlockStatement, visited)) return true;
                }

                return NeedsVmErrorCapture(switchStmt.DefaultBlockStatement, visited);
            case CaseStatement caseStmt:
                return NeedsVmErrorCapture(caseStmt.BlockStatement, visited);
            case SelectStatement selectStmt:
                foreach (var selectCase in selectStmt.Cases)
                {
                    if (NeedsVmErrorCapture(selectCase.BlockStatement, visited)) return true;
                }

                return NeedsVmErrorCapture(selectStmt.DefaultCase, visited);
            case UsingStatement usingStmt:
                return NeedsVmErrorCapture(usingStmt.BlockStatement, visited);
            default:
                if (!visited.Add(statement)) return false;
                for (var i = 0; i < statement.Count; i++)
                {
                    if (NeedsVmErrorCapture(statement[i], visited)) return true;
                }

                return false;
        }
    }

    /// <summary>语句（含嵌套块，不含嵌套函数/类声明）内是否出现 <c>throw</c>。</summary>
    private static bool ContainsThrowStatement(OldStatement? statement)
        => ContainsThrowStatement(statement, new HashSet<OldStatement>(ReferenceEqualityComparer.Instance));

    private static bool ContainsThrowStatement(OldStatement? statement, HashSet<OldStatement> visited)
    {
        switch (statement)
        {
            case null:
            case FuncInit:
            case AsyncFuncInit:
            case ClassInit:
                return false;
            case ThrowStatement:
                return true;
            case BlockStatement block:
                // 表达式位置的 throw 与 throw 语句同等对待：catch 体内的隐式链同样依赖活动处理器记录。
                if (block.HasThrowExpression) return true;
                for (var i = 0; i < block.Count; i++)
                {
                    if (ContainsThrowStatement(block[i], visited)) return true;
                }

                return false;
            case IfStatement ifStmt:
                foreach (var child in ifStmt.Children)
                {
                    if (ContainsThrowStatement(child.Block, visited)) return true;
                }

                return ContainsThrowStatement(ifStmt.ElseBlock, visited);
            case WhileStatement whileStmt:
                return ContainsThrowStatement(whileStmt.Block, visited);
            case ForStatement forStmt:
                return ContainsThrowStatement(forStmt.Block, visited);
            case ForInStatement forInStmt:
                return ContainsThrowStatement(forInStmt.Body, visited);
            case AsyncForInStatement asyncForInStmt:
                return ContainsThrowStatement(asyncForInStmt.Body, visited);
            case SwitchStatement switchStmt:
                foreach (var caseStmt in switchStmt.SwitchCaseList)
                {
                    if (ContainsThrowStatement(caseStmt.BlockStatement, visited)) return true;
                }

                return ContainsThrowStatement(switchStmt.DefaultBlockStatement, visited);
            case CaseStatement caseStmt:
                return ContainsThrowStatement(caseStmt.BlockStatement, visited);
            case SelectStatement selectStmt:
                foreach (var selectCase in selectStmt.Cases)
                {
                    if (ContainsThrowStatement(selectCase.BlockStatement, visited)) return true;
                }

                return ContainsThrowStatement(selectStmt.DefaultCase, visited);
            case TryStatement tryStmt:
                if (ContainsThrowStatement(tryStmt.TryBlock, visited)) return true;
                foreach (var clause in tryStmt.CatchClauses)
                {
                    if (ContainsThrowStatement(clause.Body, visited)) return true;
                }

                if (ContainsThrowStatement(tryStmt.ElseBlock, visited)) return true;
                return ContainsThrowStatement(tryStmt.FinallyBlock, visited);
            case UsingStatement usingStmt:
                return ContainsThrowStatement(usingStmt.BlockStatement, visited);
            default:
                if (!visited.Add(statement)) return false;
                for (var i = 0; i < statement.Count; i++)
                {
                    if (ContainsThrowStatement(statement[i], visited)) return true;
                }

                return false;
        }
    }
}