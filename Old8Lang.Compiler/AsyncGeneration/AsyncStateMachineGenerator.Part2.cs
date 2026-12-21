using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Error;
using Old8Lang.Execution;

namespace Old8Lang.AsyncGeneration;

/// <summary>Partial implementation split from AsyncStateMachineGenerator.</summary>
public partial class AsyncStateMachineGenerator
{

    /// <summary>
    /// 递归扫描语句，登记 await 状态索引与所在区域。
    /// </summary>
    /// <summary>
    /// 递归扫描语句，登记 await 状态索引与所在区域。
    /// </summary>
    /// <param name="unsupportedContext">
    /// 非 null 表示当前位置不会生成可恢复的 IL（catch/finally/defer/yield），
    /// 其中出现 await 直接报编译错误。
    /// </param>
    private void AnalyzeStatement(OldStatement? statement, AwaitRegion region, object? unsupportedContext)
    {
        switch (statement)
        {
            case null:
                return;

            case BlockStatement block:
                for (int i = 0; i < block.Count; i++)
                {
                    AnalyzeStatement(block[i], region, unsupportedContext);
                }

                return;

            case SetStatement { Value: not null } setStmt:
                AnalyzeExpression(setStmt.Value, region, unsupportedContext);
                return;

            case FuncRunStatement { Expression: not null } funcRunStmt:
                AnalyzeExpression(funcRunStmt.Expression, region, unsupportedContext);
                return;

            case ReturnStatement returnStmt:
                if (returnStmt.Expression != null)
                {
                    AnalyzeExpression(returnStmt.Expression, region, unsupportedContext);
                }

                return;

            case ThrowStatement throwStmt:
                if (throwStmt.Expression is not null)
                {
                    AnalyzeExpression(throwStmt.Expression, region, unsupportedContext);
                }

                if (throwStmt.CauseExpression is not null)
                {
                    AnalyzeExpression(throwStmt.CauseExpression, region, unsupportedContext);
                }

                return;

            case YieldStatement yieldStmt:
                if (IsAsyncGenerator)
                {
                    AnalyzeExpression(yieldStmt.YieldExpression, region, unsupportedContext);
                    if (unsupportedContext is not null)
                    {
                        throw new CompilerException(
                            $"IL 模式暂不支持 {unsupportedContext} 中的 yield：该位置无法从 MoveNext 入口恢复",
                            yieldStmt.Position);
                    }

                    var yieldState = GetAwaitNodeStateIndex(yieldStmt);
                    if (!region.DirectAwaitStates.Contains(yieldState))
                    {
                        region.DirectAwaitStates.Add(yieldState);
                    }
                }
                else
                {
                    // 非异步生成器中的 yield 没有 IL 实现，其中的 await 也无从恢复。
                    AnalyzeExpression(yieldStmt.YieldExpression, region,
                        unsupportedContext ?? UnsupportedYield);
                }
                return;

            case DeferStatement deferStmt:
                // defer 只在同步函数体里生成 IL，异步状态机中不生成，其中的 await 无法恢复。
                AnalyzeStatement(deferStmt.Statement, region,
                    unsupportedContext ?? UnsupportedDefer);
                return;

            case IfStatement ifStmt:
                foreach (var child in ifStmt.Children)
                {
                    AnalyzeExpression(child.Condition, region, unsupportedContext);
                    AnalyzeStatement(child.Block, region, unsupportedContext);
                }

                if (ifStmt.ElseBlock != null)
                {
                    AnalyzeStatement(ifStmt.ElseBlock, region, unsupportedContext);
                }

                return;

            case WhileStatement whileStmt:
                AnalyzeExpression(whileStmt.Condition, region, unsupportedContext);
                AnalyzeStatement(whileStmt.Block, region, unsupportedContext);
                return;

            case ForStatement forStmt:
                if (forStmt.Init != null) AnalyzeStatement(forStmt.Init, region, unsupportedContext);
                if (forStmt.Condition != null) AnalyzeExpression(forStmt.Condition, region, unsupportedContext);
                if (forStmt.Operation != null) AnalyzeStatement(forStmt.Operation, region, unsupportedContext);
                AnalyzeStatement(forStmt.Block, region, unsupportedContext);
                return;

            case ForInStatement forInStmt:
                AnalyzeExpression(forInStmt.Expression, region, unsupportedContext);
                {
                    // 同步 for-in 的循环体在编译器里被包进 try/finally（释放枚举器），
                    // 体内 yield/await 都属于该受保护区域，恢复时经区域入口重新派发。
                    var forInRegion = GetOrCreateRegion(forInStmt);
                    region.ChildRegions.Add(forInStmt);
                    AnalyzeStatement(forInStmt.Body, forInRegion, unsupportedContext);
                }

                return;

            case AsyncForInStatement asyncForInStmt:
                AnalyzeExpression(asyncForInStmt.Expression, region, unsupportedContext);
                if (unsupportedContext is not null)
                {
                    throw new CompilerException(
                        $"IL 模式暂不支持 {unsupportedContext} 中的 async for-in：该位置无法从 MoveNext 入口恢复",
                        asyncForInStmt.Position);
                }

                {
                    // 循环体被包在 try/finally（释放枚举器）里，MoveNext 与体内 await 都属于该受保护区域。
                    var asyncForRegion = GetOrCreateRegion(asyncForInStmt);
                    region.ChildRegions.Add(asyncForInStmt);

                    var asyncForState = GetAwaitNodeStateIndex(asyncForInStmt);
                    if (!asyncForRegion.DirectAwaitStates.Contains(asyncForState))
                    {
                        asyncForRegion.DirectAwaitStates.Add(asyncForState);
                    }

                    AnalyzeStatement(asyncForInStmt.Body, asyncForRegion, unsupportedContext);
                    return;
                }

            case SwitchStatement switchStmt:
                AnalyzeExpression(switchStmt.SwitchExpression, region, unsupportedContext);
                foreach (var caseStmt in switchStmt.SwitchCaseList)
                {
                    AnalyzeExpression(caseStmt.Expression, region, unsupportedContext);
                    AnalyzeStatement(caseStmt.BlockStatement, region, unsupportedContext);
                }

                if (switchStmt.DefaultBlockStatement != null)
                {
                    AnalyzeStatement(switchStmt.DefaultBlockStatement, region, unsupportedContext);
                }

                return;

            case SelectStatement selectStmt:
                foreach (var selectCase in selectStmt.Cases)
                {
                    AnalyzeStatement(selectCase.BlockStatement, region, unsupportedContext);
                }

                if (selectStmt.DefaultCase != null)
                {
                    AnalyzeStatement(selectStmt.DefaultCase, region, unsupportedContext);
                }

                return;

            case UsingStatement usingStmt:
                {
                    // using 体被包在 try/finally（Dispose）里，同样是可恢复的受保护区域。
                    var usingRegion = GetOrCreateRegion(usingStmt);
                    region.ChildRegions.Add(usingStmt);
                    AnalyzeExpression(usingStmt.ResourceExpression, region, unsupportedContext);
                    AnalyzeStatement(usingStmt.BlockStatement, usingRegion, unsupportedContext);
                    return;
                }

            case TryStatement tryStmt:
                {
                    // else 的挂起点同样要求「catch 体搬移」布局：else 在 catch 分派之后、
                    // 异常块之外执行，不能再按同步结构把它留在受保护区域内。
                    var hasElseSuspend = tryStmt.ElseBlock is not null && ContainsSuspendPoint(tryStmt.ElseBlock);
                    var hasAsyncCatch = hasElseSuspend ||
                                        tryStmt.CatchClauses.Any(clause => ContainsSuspendPoint(clause.Filter) || ContainsSuspendPoint(clause.Body));
                    var hasAsyncFinally = tryStmt.FinallyBlock is not null &&
                                          (ContainsSuspendPoint(tryStmt.FinallyBlock) || hasAsyncCatch);

                    if (hasAsyncCatch) _asyncCatchTryStatements.Add(tryStmt);
                    if (hasAsyncFinally) _asyncFinallyTryStatements.Add(tryStmt);

                    if (!hasAsyncCatch && !hasAsyncFinally)
                    {
                        // 普通 try/catch/finally：catch/finally 不含挂起点，维持原 CLR 结构。
                        var tryRegion = GetOrCreateRegion(tryStmt);
                        region.ChildRegions.Add(tryStmt);
                        AnalyzeStatement(tryStmt.TryBlock, tryRegion, unsupportedContext);

                        foreach (var clause in tryStmt.CatchClauses)
                        {
                            AnalyzeExpression(clause.Filter, region, unsupportedContext ?? UnsupportedCatchFilter);
                            AnalyzeStatement(clause.Body, region, unsupportedContext);
                        }

                        if (tryStmt.ElseBlock != null)
                        {
                            AnalyzeStatement(tryStmt.ElseBlock, tryRegion, unsupportedContext);
                        }

                        if (tryStmt.FinallyBlock != null)
                        {
                            AnalyzeStatement(tryStmt.FinallyBlock, region, unsupportedContext);
                        }

                        return;
                    }

                    if (hasAsyncFinally)
                    {
                        // 异步 finally：外层 guard try 捕获异常并转交搬移到外部的 finally 体。
                        var guardKey = GetFinallyGuardRegionKey(tryStmt);
                        var guardRegion = GetOrCreateRegion(guardKey);
                        region.ChildRegions.Add(guardKey);

                        if (tryStmt.CatchClauses.Count == 0)
                        {
                            // 无 catch 块：try 体直接位于 guard try 内部。
                            AnalyzeStatement(tryStmt.TryBlock, guardRegion, unsupportedContext);
                        }
                        else
                        {
                            // 有 catch 块：内层 try 位于 guard try 内部。
                            var innerTryRegion = GetOrCreateRegion(tryStmt);
                            guardRegion.ChildRegions.Add(tryStmt);
                            AnalyzeStatement(tryStmt.TryBlock, innerTryRegion, unsupportedContext);

                            foreach (var clause in tryStmt.CatchClauses)
                            {
                                AnalyzeExpression(clause.Filter, guardRegion, unsupportedContext ?? UnsupportedCatchFilter);
                                // 异步 catch 体搬移到内层 EndExceptionBlock 之后、外层 guard try 之内。
                                AnalyzeStatement(clause.Body, guardRegion, unsupportedContext);
                            }

                            if (tryStmt.ElseBlock != null)
                            {
                                // else 位于内层 catch 之外、外层 guard try 之内，可含挂起点。
                                AnalyzeStatement(tryStmt.ElseBlock, guardRegion, unsupportedContext);
                            }
                        }

                        // 异步 finally 体搬移到外层 guard EndExceptionBlock 之后，归属外层 region。
                        if (tryStmt.FinallyBlock != null)
                        {
                            AnalyzeStatement(tryStmt.FinallyBlock, region, unsupportedContext);
                        }

                        return;
                    }

                    // 仅异步 catch（无 finally）：try 在内层受保护块，catch 体搬移到外层 region。
                    {
                        var tryRegion = GetOrCreateRegion(tryStmt);
                        region.ChildRegions.Add(tryStmt);
                        AnalyzeStatement(tryStmt.TryBlock, tryRegion, unsupportedContext);

                        foreach (var clause in tryStmt.CatchClauses)
                        {
                            AnalyzeExpression(clause.Filter, region, unsupportedContext ?? UnsupportedCatchFilter);
                            AnalyzeStatement(clause.Body, region, unsupportedContext);
                        }

                        if (tryStmt.ElseBlock != null)
                        {
                            AnalyzeStatement(tryStmt.ElseBlock, region, unsupportedContext);
                        }

                        return;
                    }
                }

            default:
                // 未显式识别的语句：按 AST 的子项兜底遍历，避免漏掉 await。
                for (int i = 0; i < statement.Count; i++)
                {
                    AnalyzeStatement(statement[i], region, unsupportedContext);
                }

                return;
        }
    }

    private AwaitRegion GetOrCreateRegion(object regionNode)
    {
        if (_regions.TryGetValue(regionNode, out var region)) return region;
        region = new AwaitRegion();
        _regions[regionNode] = region;
        return region;
    }
}
