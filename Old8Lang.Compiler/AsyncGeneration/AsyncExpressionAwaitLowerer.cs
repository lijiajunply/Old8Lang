using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.AsyncGeneration;

/// <summary>
/// 异步状态机表达式内 <c>await</c> 预降级器。
/// </summary>
/// <remarks>
/// CLR 在受保护区域挂起（<c>leave</c>）要求求值栈为空；当 <c>await</c> 位于复合表达式内部
/// （如 <c>1 + await f()</c>、<c>PrintLine(await f())</c>、集合/元组/字典/索引/切片/模板字面量等）时，
/// 求值栈上会残留中间值。本降级器在分析与 IL 生成前，按从左到右求值顺序把前序子表达式与
/// <c>AwaitExpression</c> 提升到语句前的临时变量赋值（<c>__async_await_tmp_N &lt;- ...</c>），
/// 并直接保留原始 <see cref="AwaitExpression"/> 实例引用，确保挂起点位于栈空位置且索引映射不变。
/// </remarks>
internal sealed class AsyncExpressionAwaitLowerer(bool isAsyncGenerator)
{
    /// <summary>await 求值顺序展开时合成临时变量的名字前缀（不属于用户块作用域）。</summary>
    public const string TempVariablePrefix = "<>__async_tmp_";

    internal int TempCounter { get; set; }

    public BlockStatement LowerBlock(BlockStatement block)
    {
        if (!BlockNeedsLowering(block))
        {
            return block;
        }

        var statements = new List<IOldLangTree>(block.ImportStatements.Count + block.OtherStatements.Count);
        statements.AddRange(block.ImportStatements);

        foreach (var stmt in block.OtherStatements)
        {
            LowerStatementInto(stmt, statements);
        }

        return new BlockStatement(statements, block.Position, block.EndPosition);
    }

    private bool BlockNeedsLowering(BlockStatement block)
    {
        foreach (var stmt in block.OtherStatements)
        {
            if (StatementNeedsLowering(stmt))
            {
                return true;
            }
        }

        return false;
    }

    private bool StatementNeedsLowering(OldStatement? stmt)
    {
        switch (stmt)
        {
            case null:
            case DeferStatement:
            case FuncInit:
            case AsyncFuncInit:
            case ClassInit:
                return false;

            case BlockStatement block:
                return BlockNeedsLowering(block);

            case SetStatement setStmt:
                if (setStmt.LeftExpression is not null && ContainsAwait(setStmt.LeftExpression))
                {
                    return true;
                }

                return ExpressionNeedsLowering(setStmt.Value, allowTopLevelAwait: setStmt.LeftExpression is null);

            case FuncRunStatement funcRunStmt:
                return ExpressionNeedsLowering(funcRunStmt.Expression, allowTopLevelAwait: true);

            case ReturnStatement returnStmt:
                return ExpressionNeedsLowering(returnStmt.Expression, allowTopLevelAwait: true);

            case ThrowStatement throwStmt:
                return ExpressionNeedsLowering(throwStmt.Expression, allowTopLevelAwait: true) ||
                       ExpressionNeedsLowering(throwStmt.CauseExpression, allowTopLevelAwait: true);

            case YieldStatement yieldStmt:
                return isAsyncGenerator && ExpressionNeedsLowering(yieldStmt.YieldExpression, allowTopLevelAwait: true);

            case IfStatement ifStmt:
                foreach (var child in ifStmt.Children)
                {
                    if (ContainsAwait(child.Condition) || BlockNeedsLowering(child.Block))
                    {
                        return true;
                    }
                }

                return ifStmt.ElseBlock is not null && BlockNeedsLowering(ifStmt.ElseBlock);

            case WhileStatement whileStmt:
                return ContainsAwait(whileStmt.Condition) || StatementNeedsLowering(whileStmt.Block);

            case ForStatement forStmt:
                return StatementNeedsLowering(forStmt.Init) ||
                       ContainsAwait(forStmt.Condition) ||
                       StatementNeedsLowering(forStmt.Operation) ||
                       StatementNeedsLowering(forStmt.Block);

            case ForInStatement forInStmt:
                return ContainsAwait(forInStmt.Expression) || StatementNeedsLowering(forInStmt.Body);

            case AsyncForInStatement asyncForInStmt:
                return ExpressionNeedsLowering(asyncForInStmt.Expression, allowTopLevelAwait: true) ||
                       StatementNeedsLowering(asyncForInStmt.Body);

            case SwitchStatement switchStmt:
                if (ContainsAwait(switchStmt.SwitchExpression))
                {
                    return true;
                }

                foreach (var c in switchStmt.SwitchCaseList)
                {
                    if (StatementNeedsLowering(c.BlockStatement))
                    {
                        return true;
                    }
                }

                return switchStmt.DefaultBlockStatement is not null &&
                       BlockNeedsLowering(switchStmt.DefaultBlockStatement);

            case TryStatement tryStmt:
                if (BlockNeedsLowering(tryStmt.TryBlock))
                {
                    return true;
                }

                foreach (var clause in tryStmt.CatchClauses)
                {
                    if (BlockNeedsLowering(clause.Body))
                    {
                        return true;
                    }
                }

                if (tryStmt.ElseBlock is not null && BlockNeedsLowering(tryStmt.ElseBlock))
                {
                    return true;
                }

                return tryStmt.FinallyBlock is not null && BlockNeedsLowering(tryStmt.FinallyBlock);

            case UsingStatement usingStmt:
                return ExpressionNeedsLowering(usingStmt.ResourceExpression, allowTopLevelAwait: true) ||
                       BlockNeedsLowering(usingStmt.BlockStatement);

            default:
                return false;
        }
    }

    private static bool ExpressionNeedsLowering(LangExpression? expr, bool allowTopLevelAwait)
    {
        if (expr is null)
        {
            return false;
        }

        if (expr is AwaitExpression awaitExpr)
        {
            return !allowTopLevelAwait || ContainsAwait(awaitExpr.Expression);
        }

        return ContainsAwait(expr);
    }

    internal static bool ContainsAwait(LangExpression? expr)
    {
        switch (expr)
        {
            case null:
                return false;
            case AwaitExpression:
                return true;
            case Operation op:
                return ContainsAwait(op.Left) || ContainsAwait(op.Right);
            case CallExpression call:
                return call.Arguments.Any(ContainsAwait) ||
                       (call.NamedArguments?.Any(na => ContainsAwait(na.Value)) ?? false);
            case Instance inst:
                return inst.Ids.Any(ContainsAwait) ||
                       (inst.NamedArgs?.Any(na => ContainsAwait(na.Value)) ?? false);
            case FunctionCallExpression funcCall:
                return ContainsAwait(funcCall.FunctionExpression) ||
                       funcCall.Arguments.Any(ContainsAwait) ||
                       funcCall.NamedArguments.Any(na => ContainsAwait(na.Value));
            case TernaryExpression ternary:
                return ContainsAwait(ternary.Condition) ||
                       ContainsAwait(ternary.TrueExpression) ||
                       ContainsAwait(ternary.FalseExpression);
            case ThrowExpression throwExpr:
                return ContainsAwait(throwExpr.Expression) ||
                       ContainsAwait(throwExpr.CauseExpression);
            case StringTemplateValue template:
                return template.ExpressionList.Any(ContainsAwait);
            case ListLiteralExpression list:
                return list.Elements.Any(ContainsAwait);
            case ArrayLiteralExpression arr:
                return arr.Elements.Any(ContainsAwait);
            case TupleLiteralExpression tuple:
                return tuple.Elements.Any(ContainsAwait);
            case DictionaryLiteralExpression dict:
                return dict.Entries.Any(e => ContainsAwait(e.Key) || ContainsAwait(e.Value));
            case RangeLiteralExpression range:
                return ContainsAwait(range.Start) || ContainsAwait(range.End) || ContainsAwait(range.Step);
            case SliceExpression slice:
                return ContainsAwait(slice.Start) || ContainsAwait(slice.End) || ContainsAwait(slice.Step);
            case IndexExpression idx:
                return ContainsAwait(idx.Target) || ContainsAwait(idx.Key);
            case NestedIndexExpression nestedIdx:
                return ContainsAwait(nestedIdx.Target) || ContainsAwait(nestedIdx.Index);
            case NestedSliceExpression nestedSlice:
                return ContainsAwait(nestedSlice.Target) || ContainsAwait(nestedSlice.Start) ||
                       ContainsAwait(nestedSlice.End) || ContainsAwait(nestedSlice.Step);
            case ListLangValue listVal:
                return listVal.Values.Any(ContainsAwait);
            case ArrayLangValue arrVal:
                return arrVal.Values.Any(ContainsAwait);
            case SpreadElementExpression spread:
                return ContainsAwait(spread.Expression);
            case LazyComprehension lazy:
                // 外层来源在创建时立即求值；筛选/投影/内层来源延迟执行。
                // 任一位置含 await 都需要进入降级器：能提升的按栈空位置提升，延迟部分报明确错误。
                foreach (var loop in lazy.Flatten())
                {
                    if (ContainsAwait(loop.Iterable) || ContainsAwait(loop.Condition))
                    {
                        return true;
                    }
                }

                return ContainsAwait(lazy.Expression);
            default:
                return false;
        }
    }

    internal void LowerStatementInto(OldStatement stmt, List<IOldLangTree> output)
    {
        switch (stmt)
        {
            case BlockStatement block:
                output.Add(LowerBlock(block));
                return;

            case SetStatement setStmt:
            {
                if (setStmt.LeftExpression is not null)
                {
                    var loweredLeft = this.LowerExpression(setStmt.LeftExpression, output, hoistDirectAwait: false);
                    var loweredValue = this.LowerExpression(setStmt.Value, output, hoistDirectAwait: true);
                    output.Add(new SetStatement(loweredLeft, loweredValue, setStmt.Position));
                }
                else if (setStmt.Value is AwaitExpression directAwait && !ContainsAwait(directAwait.Expression))
                {
                    output.Add(setStmt);
                }
                else
                {
                    var loweredValue = this.LowerExpression(setStmt.Value, output, hoistDirectAwait: false);
                    output.Add(setStmt.DestructuringPattern is not null
                        ? new SetStatement(setStmt.DestructuringPattern, loweredValue, setStmt.Position)
                        : new SetStatement(setStmt.Id!, loweredValue, setStmt.Position));
                }

                return;
            }

            case FuncRunStatement { Expression: not null } funcRunStmt:
            {
                if (funcRunStmt.Expression is AwaitExpression directAwait && !ContainsAwait(directAwait.Expression))
                {
                    output.Add(funcRunStmt);
                }
                else
                {
                    var loweredExpr = this.LowerExpression(funcRunStmt.Expression, output, hoistDirectAwait: false);
                    output.Add(new FuncRunStatement(loweredExpr, funcRunStmt.Position));
                }

                return;
            }

            case ReturnStatement returnStmt:
            {
                if (returnStmt.Expression is null ||
                    (returnStmt.Expression is AwaitExpression directAwait && !ContainsAwait(directAwait.Expression)))
                {
                    output.Add(returnStmt);
                }
                else
                {
                    var loweredExpr = this.LowerExpression(returnStmt.Expression, output, hoistDirectAwait: false);
                    output.Add(new ReturnStatement(loweredExpr, returnStmt.Position));
                }

                return;
            }

            case ThrowStatement throwStmt:
            {
                if (throwStmt.IsBare)
                {
                    output.Add(throwStmt);
                }
                else if (throwStmt.CauseExpression is null &&
                         throwStmt.Expression is AwaitExpression directAwait &&
                         !ContainsAwait(directAwait.Expression))
                {
                    output.Add(throwStmt);
                }
                else if (throwStmt.CauseExpression is null)
                {
                    var loweredExpr = this.LowerExpression(throwStmt.Expression!, output, hoistDirectAwait: false);
                    output.Add(new ThrowStatement(loweredExpr, throwStmt.Position));
                }
                else
                {
                    var loweredExpr = this.LowerExpression(throwStmt.Expression!, output, hoistDirectAwait: true);
                    var loweredCause = this.LowerExpression(throwStmt.CauseExpression, output, hoistDirectAwait: true);
                    output.Add(new ThrowStatement(loweredExpr, loweredCause, throwStmt.FromPosition, throwStmt.Position));
                }

                return;
            }

            case YieldStatement yieldStmt when isAsyncGenerator:
            {
                if (yieldStmt.YieldExpression is AwaitExpression directAwait && !ContainsAwait(directAwait.Expression))
                {
                    output.Add(yieldStmt);
                }
                else
                {
                    var loweredExpr = this.LowerExpression(yieldStmt.YieldExpression, output, hoistDirectAwait: false);
                    output.Add(new YieldStatement(loweredExpr, yieldStmt.Position));
                }

                return;
            }

            case IfStatement ifStmt:
                LowerIfStatementInto(ifStmt, output);
                return;

            case WhileStatement whileStmt:
                this.LowerWhileStatementInto(whileStmt, output);
                return;

            case ForStatement forStmt:
            {
                if (!StatementNeedsLowering(forStmt))
                {
                    output.Add(forStmt);
                    return;
                }

                // 仅当体/初始化/增量可降级；条件含 await 时展开为 while 语义块
                if (ContainsAwait(forStmt.Condition) || StatementNeedsLowering(forStmt.Operation))
                {
                    var outerStmts = new List<IOldLangTree>();
                    LowerStatementInto(forStmt.Init, outerStmts);
                    var loopBody = new List<IOldLangTree>();
                    var loweredCond = this.LowerExpression(forStmt.Condition, loopBody, hoistDirectAwait: true);
                    var breakBlock = new BlockStatement([new BreakStatement(forStmt.Position)], forStmt.Position);
                    var negated = new Operation(null, LangTokenType.Exclamation, loweredCond, forStmt.Position);
                    loopBody.Add(new IfStatement(new IfChild(negated, breakBlock, forStmt.Position), [], null, forStmt.Position));
                    LowerStatementInto(forStmt.Block, loopBody);
                    LowerStatementInto(forStmt.Operation, loopBody);
                    var trueLiteral = new ScalarLiteralExpression(LiteralSyntax.Bool(true, forStmt.Position));
                    outerStmts.Add(new WhileStatement(trueLiteral, new BlockStatement(loopBody, forStmt.Position), forStmt.Position));
                    output.Add(new BlockStatement(outerStmts, forStmt.Position));
                }
                else
                {
                    var loweredBody = LowerBlock(forStmt.Block);
                    output.Add(new ForStatement(forStmt.Init, forStmt.Condition, forStmt.Operation, loweredBody, forStmt.Position));
                }

                return;
            }

            case ForInStatement forInStmt:
            {
                var loweredExpr = this.LowerExpression(forInStmt.Expression, output, hoistDirectAwait: true);
                var loweredBody = LowerSingleStatement(forInStmt.Body);
                var additionalIds = forInStmt.Ids.Count > 1 ? forInStmt.Ids.Skip(1).ToList() : null;
                output.Add(new ForInStatement(forInStmt.Id, loweredExpr, loweredBody, forInStmt.Position, additionalIds));
                return;
            }

            case AsyncForInStatement asyncForInStmt:
            {
                var loweredExpr = this.LowerExpression(asyncForInStmt.Expression, output, hoistDirectAwait: false);
                var loweredBody = LowerSingleStatement(asyncForInStmt.Body);
                var additionalIds = asyncForInStmt.Ids.Count > 1 ? asyncForInStmt.Ids.Skip(1).ToList() : null;
                output.Add(new AsyncForInStatement(asyncForInStmt.Id, loweredExpr, loweredBody, asyncForInStmt.Position, additionalIds));
                return;
            }

            case SwitchStatement switchStmt:
            {
                var loweredExpr = this.LowerExpression(switchStmt.SwitchExpression, output, hoistDirectAwait: true);
                var loweredCases = switchStmt.SwitchCaseList
                    .Select(c => new CaseStatement(
                        c.Expression,
                        LowerBlock(c.BlockStatement),
                        c.Position))
                    .ToList();
                var loweredDefault = switchStmt.DefaultBlockStatement is not null
                    ? LowerBlock(switchStmt.DefaultBlockStatement)
                    : null;
                output.Add(new SwitchStatement(loweredExpr, loweredCases, loweredDefault, switchStmt.Position));
                return;
            }

            case TryStatement tryStmt:
            {
                var loweredTry = LowerBlock(tryStmt.TryBlock);
                var loweredCatches = tryStmt.CatchClauses
                    .Select(clause => new CatchClause(
                        clause.Types,
                        clause.BindingKind,
                        clause.Variable,
                        clause.Filter,
                        LowerBlock(clause.Body),
                        clause.Position,
                        clause.EndPosition))
                    .ToList();
                var loweredFinally = tryStmt.FinallyBlock is not null
                    ? LowerBlock(tryStmt.FinallyBlock)
                    : null;
                var loweredElse = tryStmt.ElseBlock is not null
                    ? LowerBlock(tryStmt.ElseBlock)
                    : null;
                output.Add(new TryStatement(loweredTry, loweredCatches, loweredElse, loweredFinally, tryStmt.Position));
                return;
            }

            case UsingStatement usingStmt:
            {
                var loweredResource = this.LowerExpression(usingStmt.ResourceExpression, output, hoistDirectAwait: false);
                var loweredBody = LowerBlock(usingStmt.BlockStatement);
                output.Add(new UsingStatement(usingStmt.VariableName, loweredResource, loweredBody,
                    usingStmt.Position, usingStmt.VariablePosition));
                return;
            }

            default:
                output.Add(stmt);
                return;
        }
    }

    internal OldStatement LowerSingleStatement(OldStatement stmt)
    {
        if (stmt is BlockStatement block)
        {
            return LowerBlock(block);
        }

        var stmts = new List<IOldLangTree>();
        LowerStatementInto(stmt, stmts);
        if (stmts.Count == 1 && stmts[0] is OldStatement single)
        {
            return single;
        }

        return new BlockStatement(stmts, stmt.Position);
    }

    private void LowerIfStatementInto(IfStatement ifStmt, List<IOldLangTree> output)
    {
        var children = ifStmt.Children.ToList();
        if (children.Any(c => ContainsAwait(c.Condition) && this.ContainsPatternBinding(c.Condition)))
        {
            this.LowerPatternAwaitIfStatement(ifStmt, children, output);
            return;
        }

        var loweredElse = ifStmt.ElseBlock is not null ? LowerBlock(ifStmt.ElseBlock) : null;

        // 若任意 elif 条件含 await，从右往左折叠为 nested else { <hoisted>; if ... }，保证短路求值语义。
        var hasElifAwait = children.Skip(1).Any(c => ContainsAwait(c.Condition));
        if (hasElifAwait)
        {
            BlockStatement? currentElse = loweredElse;
            for (var i = children.Count - 1; i >= 1; i--)
            {
                var branch = children[i];
                var branchStmts = new List<IOldLangTree>();
                var cond = this.LowerExpression(branch.Condition, branchStmts, hoistDirectAwait: true);
                branchStmts.Add(new IfStatement(
                    new IfChild(cond, LowerBlock(branch.Block), branch.Position),
                    [],
                    currentElse,
                    branch.Position));
                currentElse = new BlockStatement(branchStmts, branch.Position);
            }

            var first = children[0];
            var firstCond = this.LowerExpression(first.Condition, output, hoistDirectAwait: true);
            output.Add(new IfStatement(
                new IfChild(firstCond, LowerBlock(first.Block), first.Position),
                [],
                currentElse,
                ifStmt.Position));
            return;
        }

        var head = children[0];
        var loweredHeadCond = this.LowerExpression(head.Condition, output, hoistDirectAwait: true);
        var loweredHead = new IfChild(loweredHeadCond, LowerBlock(head.Block), head.Position);
        var loweredElifs = children.Skip(1)
            .Select(c => (IfChild?)new IfChild(c.Condition, LowerBlock(c.Block), c.Position))
            .ToList();
        output.Add(new IfStatement(loweredHead, loweredElifs, loweredElse, ifStmt.Position));
    }
}
