using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.AsyncGeneration;

/// <summary>异步 await 预降级的模式/循环/表达式遍历辅助。</summary>
internal static class AsyncExpressionAwaitLoweringPatternHelpers
{
    internal static bool ContainsPatternBinding(this AsyncExpressionAwaitLowerer state, LangExpression? expression)
    {
        switch (expression)
        {
            case null:
                return false;
            case PatternConditionExpression pattern:
                return pattern.BindingNames.Count > 0 || state.ContainsPatternBinding(pattern.MatchedValue);
            case Operation op:
                return state.ContainsPatternBinding(op.Left) || state.ContainsPatternBinding(op.Right);
            default:
                return false;
        }
    }

    internal static List<LangExpression> SplitAndTerms(this AsyncExpressionAwaitLowerer state, LangExpression expression)
    {
        var terms = new List<LangExpression>();
        Collect(expression, terms);
        return terms;

        static void Collect(LangExpression current, List<LangExpression> result)
        {
            if (current is Operation { Opera: LangTokenType.And, Left: not null, Right: not null } op)
            {
                Collect(op.Left, result);
                Collect(op.Right, result);
                return;
            }

            result.Add(current);
        }
    }

    internal static void LowerPatternAwaitIfStatement(this AsyncExpressionAwaitLowerer state, IfStatement ifStmt, List<IfChild> children,
        List<IOldLangTree> output)
    {
        // and 右侧的 await 若含条件模式，不能让模式绑定留在临时短路 if 的块作用域内；
        // 改为按分支求值并逐项嵌套 if，使绑定作用域覆盖后续项与真实分支体。
        var matchedId = state.CreateTempId(ifStmt.Position);
        var falseValue = new ScalarLiteralExpression(LiteralSyntax.Bool(false, ifStmt.Position));
        output.Add(new SetStatement(matchedId, falseValue, ifStmt.Position));

        foreach (var branch in children)
        {
            var branchBody = state.BuildPatternAwaitBranchBody(branch.Condition, state.LowerBlock(branch.Block),
                matchedId, branch.Position);
            var notMatched = new Operation(null, LangTokenType.Exclamation, matchedId, branch.Position);
            output.Add(new IfStatement(
                new IfChild(notMatched, branchBody, branch.Position),
                [],
                null,
                ifStmt.Position));
        }

        if (ifStmt.ElseBlock is not null)
        {
            var notMatched = new Operation(null, LangTokenType.Exclamation, matchedId, ifStmt.Position);
            output.Add(new IfStatement(
                new IfChild(notMatched, state.LowerBlock(ifStmt.ElseBlock), ifStmt.Position),
                [],
                null,
                ifStmt.Position));
        }
    }

    internal static BlockStatement BuildPatternAwaitBranchBody(this AsyncExpressionAwaitLowerer state, LangExpression condition, BlockStatement loweredBody,
        LangId matchedId, SourcePosition position)
    {
        var terms = state.SplitAndTerms(condition);

        BlockStatement BuildTerm(int index)
        {
            if (index >= terms.Count)
            {
                var trueValue = new ScalarLiteralExpression(LiteralSyntax.Bool(true, position));
                return new BlockStatement(
                    [new SetStatement(matchedId, trueValue, position), loweredBody], position);
            }

            var term = terms[index];
            var prefix = new List<IOldLangTree>();
            var loweredTerm = state.LowerExpression(term, prefix, hoistDirectAwait: true);
            var nested = BuildTerm(index + 1);
            var statements = new List<IOldLangTree>(prefix.Count + 1);
            statements.AddRange(prefix);
            statements.Add(new IfStatement(
                new IfChild(loweredTerm, nested, term.Position),
                [],
                null,
                term.Position));
            return new BlockStatement(statements, position);
        }

        return BuildTerm(0);
    }

    internal static void LowerWhileStatementInto(this AsyncExpressionAwaitLowerer state, WhileStatement whileStmt, List<IOldLangTree> output)
    {
        if (!AsyncExpressionAwaitLowerer.ContainsAwait(whileStmt.Condition))
        {
            output.Add(new WhileStatement(whileStmt.Condition, state.LowerSingleStatement(whileStmt.Block), whileStmt.Position));
            return;
        }

        var loopStmts = new List<IOldLangTree>();
        var loweredCond = state.LowerExpression(whileStmt.Condition, loopStmts, hoistDirectAwait: true);
        var breakBlock = new BlockStatement([new BreakStatement(whileStmt.Position)], whileStmt.Position);
        var negated = new Operation(null, LangTokenType.Exclamation, loweredCond, whileStmt.Position);
        loopStmts.Add(new IfStatement(new IfChild(negated, breakBlock, whileStmt.Position), [], null, whileStmt.Position));
        state.LowerStatementInto(whileStmt.Block, loopStmts);

        var trueLiteral = new ScalarLiteralExpression(LiteralSyntax.Bool(true, whileStmt.Position));
        output.Add(new WhileStatement(trueLiteral, new BlockStatement(loopStmts, whileStmt.Position), whileStmt.Position));
    }

    internal static LangExpression LowerExpression(this AsyncExpressionAwaitLowerer state, LangExpression expr, List<IOldLangTree> prefix, bool hoistDirectAwait)
    {
        if (!AsyncExpressionAwaitLowerer.ContainsAwait(expr))
        {
            return expr;
        }

        switch (expr)
        {
            case AwaitExpression awaitExpr:
            {
                AwaitExpression targetAwait = awaitExpr;
                if (AsyncExpressionAwaitLowerer.ContainsAwait(awaitExpr.Expression))
                {
                    var loweredInner = state.LowerExpression(awaitExpr.Expression, prefix, hoistDirectAwait: true);
                    targetAwait = new AwaitExpression(loweredInner, awaitExpr.Position);
                }

                if (!hoistDirectAwait)
                {
                    return targetAwait;
                }

                return state.HoistToTemp(targetAwait, prefix);
            }

            // 惰性推导式：外层来源在创建时立即求值，其中的 await 可以提升到栈空位置；
            // 筛选/投影/内层来源由延迟回调执行，await 无法从 MoveNext 入口恢复。
            case LazyComprehension lazy:
            {
                foreach (var loop in lazy.Flatten().Skip(1))
                {
                    if (AsyncExpressionAwaitLowerer.ContainsAwait(loop.Iterable) || AsyncExpressionAwaitLowerer.ContainsAwait(loop.Condition))
                    {
                        throw new CompilerException(
                            "IL 模式暂不支持惰性推导式延迟部分（内层来源或筛选条件）中的 await",
                            lazy.Position);
                    }
                }

                if (AsyncExpressionAwaitLowerer.ContainsAwait(lazy.Condition))
                {
                    throw new CompilerException(
                        "IL 模式暂不支持惰性推导式筛选条件中的 await",
                        lazy.Position);
                }

                if (AsyncExpressionAwaitLowerer.ContainsAwait(lazy.Expression))
                {
                    throw new CompilerException(
                        "IL 模式暂不支持惰性推导式投影表达式中的 await",
                        lazy.Position);
                }

                var loweredIterable = state.LowerExpression(lazy.Iterable, prefix, hoistDirectAwait: true);
                return new LazyComprehension(lazy.Expression, lazy.Variable, loweredIterable,
                    lazy.Condition, lazy.NestedLoops, lazy.Position);
            }

            case PatternConditionExpression pattern:
            {
                var loweredMatchedValue = state.LowerExpression(pattern.MatchedValue, prefix, hoistDirectAwait: true);
                return new PatternConditionExpression(loweredMatchedValue, pattern.TypeName, pattern.BindingName,
                    pattern.Structure, pattern.Position);
            }

            case Operation op:
                return state.LowerOperation(op, prefix);

            case CallExpression call:
            {
                var loweredArgs = state.LowerSequence(call.Arguments, prefix, forceHoistAllAwaits: true);
                List<NamedArgument>? loweredNamed = null;
                if (call.NamedArguments is { Count: > 0 })
                {
                    var namedValues = state.LowerSequence(
                        [.. call.NamedArguments.Select(n => n.Value)],
                        prefix,
                        forceHoistAllAwaits: true);
                    loweredNamed = [];
                    for (var i = 0; i < call.NamedArguments.Count; i++)
                    {
                        var orig = call.NamedArguments[i];
                        loweredNamed.Add(new NamedArgument(orig.Name, namedValues[i], orig.Position));
                    }
                }

                return new CallExpression(call.Id, loweredArgs, loweredNamed, call.Position);
            }

            case Instance inst:
            {
                var loweredArgs = state.LowerSequence(inst.Ids, prefix, forceHoistAllAwaits: true);
                List<NamedArgument>? loweredNamed = null;
                if (inst.NamedArgs is { Count: > 0 })
                {
                    var namedValues = state.LowerSequence(
                        [.. inst.NamedArgs.Select(n => n.Value)],
                        prefix,
                        forceHoistAllAwaits: true);
                    loweredNamed = [];
                    for (var i = 0; i < inst.NamedArgs.Count; i++)
                    {
                        var orig = inst.NamedArgs[i];
                        loweredNamed.Add(new NamedArgument(orig.Name, namedValues[i], orig.Position));
                    }
                }

                return new Instance(inst.Id, loweredArgs, loweredNamed ?? [], inst.Position);
            }

            case FunctionCallExpression funcCall:
            {
                var argsHaveAwait = funcCall.Arguments.Any(AsyncExpressionAwaitLowerer.ContainsAwait) ||
                                    funcCall.NamedArguments.Any(n => AsyncExpressionAwaitLowerer.ContainsAwait(n.Value));
                var loweredTarget = state.LowerExpression(funcCall.FunctionExpression, prefix, hoistDirectAwait: true);
                if (argsHaveAwait && !state.IsPureIdentifier(loweredTarget))
                {
                    loweredTarget = state.HoistToTemp(loweredTarget, prefix);
                }

                var loweredArgs = state.LowerSequence(funcCall.Arguments, prefix, forceHoistAllAwaits: true);
                var loweredNamed = new List<NamedArgument>();
                if (funcCall.NamedArguments.Count > 0)
                {
                    var namedValues = state.LowerSequence(
                        [.. funcCall.NamedArguments.Select(n => n.Value)],
                        prefix,
                        forceHoistAllAwaits: true);
                    for (var i = 0; i < funcCall.NamedArguments.Count; i++)
                    {
                        var orig = funcCall.NamedArguments[i];
                        loweredNamed.Add(new NamedArgument(orig.Name, namedValues[i], orig.Position));
                    }
                }

                return new FunctionCallExpression(loweredTarget, loweredArgs, loweredNamed, funcCall.Position);
            }

            case TernaryExpression ternary:
            {
                var cond = state.LowerExpression(ternary.Condition, prefix, hoistDirectAwait: true);
                if (!AsyncExpressionAwaitLowerer.ContainsAwait(ternary.TrueExpression) && !AsyncExpressionAwaitLowerer.ContainsAwait(ternary.FalseExpression))
                {
                    return new TernaryExpression(cond, ternary.TrueExpression, ternary.FalseExpression, ternary.Position);
                }

                var resultId = state.CreateTempId(ternary.Position);
                var trueStmts = new List<IOldLangTree>();
                var loweredTrue = state.LowerExpression(ternary.TrueExpression, trueStmts, hoistDirectAwait: false);
                trueStmts.Add(new SetStatement(resultId, loweredTrue, ternary.TrueExpression.Position));

                var falseStmts = new List<IOldLangTree>();
                var loweredFalse = state.LowerExpression(ternary.FalseExpression, falseStmts, hoistDirectAwait: false);
                falseStmts.Add(new SetStatement(resultId, loweredFalse, ternary.FalseExpression.Position));

                prefix.Add(new IfStatement(
                    new IfChild(cond, new BlockStatement(trueStmts, ternary.Position), ternary.Position),
                    [],
                    new BlockStatement(falseStmts, ternary.Position),
                    ternary.Position));
                return resultId;
            }

            // throw 表达式：载荷先求值、原因后求值，随后必然抛出；
            // 直接 await 提升到当前栈空位置，其后的求值仍在当前分支内执行。
            case ThrowExpression throwExpr:
            {
                var loweredPayload = state.LowerExpression(throwExpr.Expression, prefix, hoistDirectAwait: true);
                LangExpression? loweredCause = null;
                if (throwExpr.HasExplicitCause)
                {
                    loweredCause = state.LowerExpression(throwExpr.CauseExpression!, prefix, hoistDirectAwait: true);
                }

                return new ThrowExpression(loweredPayload, loweredCause, throwExpr.FromPosition, throwExpr.Position);
            }

            case StringTemplateValue template:
            {
                var parts = state.LowerSequence(template.ExpressionList, prefix, forceHoistAllAwaits: true);
                return new StringTemplateValue(parts, template.Position, template.IsRaw, template.FormatSpecs);
            }

            case ListLiteralExpression list:
            {
                var items = state.LowerSequence(list.Elements, prefix, forceHoistAllAwaits: true);
                return new ListLiteralExpression(items, list.Position);
            }

            case ArrayLiteralExpression arr:
            {
                var items = state.LowerSequence(arr.Elements, prefix, forceHoistAllAwaits: true);
                return new ArrayLiteralExpression(items, arr.Position);
            }

            case TupleLiteralExpression tuple:
            {
                var items = state.LowerSequence(tuple.Elements, prefix, forceHoistAllAwaits: true);
                return new TupleLiteralExpression(items, tuple.FieldNames, tuple.Position);
            }

            case DictionaryLiteralExpression dict:
            {
                var flat = new List<LangExpression>(dict.Entries.Count * 2);
                foreach (var entry in dict.Entries)
                {
                    flat.Add(entry.Key);
                    flat.Add(entry.Value);
                }

                var loweredFlat = state.LowerSequence(flat, prefix, forceHoistAllAwaits: true);
                var entries = new List<KeyValuePair<LangExpression, LangExpression>>(dict.Entries.Count);
                for (var i = 0; i < dict.Entries.Count; i++)
                {
                    entries.Add(new KeyValuePair<LangExpression, LangExpression>(loweredFlat[i * 2], loweredFlat[i * 2 + 1]));
                }

                return new DictionaryLiteralExpression(entries, dict.Position);
            }

            case RangeLiteralExpression range:
            {
                var items = new List<LangExpression>();
                if (range.Start is not null) items.Add(range.Start);
                if (range.End is not null) items.Add(range.End);
                if (range.Step is not null) items.Add(range.Step);
                var lowered = state.LowerSequence(items, prefix, forceHoistAllAwaits: true);
                var idx = 0;
                var start = range.Start is not null ? lowered[idx++] : null;
                var end = range.End is not null ? lowered[idx++] : null;
                var step = range.Step is not null ? lowered[idx] : null;
                return new RangeLiteralExpression(start, end, range.Position, range.IncludeStart, range.IncludeEnd, step);
            }

            case SliceExpression slice:
            {
                var items = new List<LangExpression>();
                if (slice.Start is not null) items.Add(slice.Start);
                if (slice.End is not null) items.Add(slice.End);
                if (slice.Step is not null) items.Add(slice.Step);
                var lowered = state.LowerSequence(items, prefix, forceHoistAllAwaits: true);
                var idx = 0;
                var start = slice.Start is not null ? lowered[idx++] : null;
                var end = slice.End is not null ? lowered[idx++] : null;
                var step = slice.Step is not null ? lowered[idx] : null;
                return new SliceExpression(slice.Id, start, end, step);
            }

            case IndexExpression indexExpr:
            {
                if (indexExpr.IsSafe && AsyncExpressionAwaitLowerer.ContainsAwait(indexExpr.Key))
                    return state.LowerSafeIndexAwait(indexExpr.Target, indexExpr.Key, indexExpr.Position, prefix);

                var keyHasAwait = AsyncExpressionAwaitLowerer.ContainsAwait(indexExpr.Key);
                var target = state.LowerExpression(indexExpr.Target, prefix, hoistDirectAwait: true);
                var targetId = target as LangId ?? state.HoistToTemp(target, prefix);
                if (keyHasAwait)
                    targetId = state.HoistToTemp(targetId, prefix);
                var key = state.LowerExpression(indexExpr.Key, prefix, hoistDirectAwait: true);
                return new IndexExpression(targetId, key, indexExpr.Position, indexExpr.IsSafe);
            }

            case NestedIndexExpression nestedIdx:
            {
                if (nestedIdx.IsSafe && AsyncExpressionAwaitLowerer.ContainsAwait(nestedIdx.Index))
                    return state.LowerSafeIndexAwait(nestedIdx.Target, nestedIdx.Index, nestedIdx.Position, prefix);

                var indexHasAwait = AsyncExpressionAwaitLowerer.ContainsAwait(nestedIdx.Index);
                var target = state.LowerExpression(nestedIdx.Target, prefix, hoistDirectAwait: true);
                if (indexHasAwait)
                    target = state.HoistToTemp(target, prefix);
                var index = state.LowerExpression(nestedIdx.Index, prefix, hoistDirectAwait: true);
                return new NestedIndexExpression(target, index, nestedIdx.Position, nestedIdx.IsSafe);
            }

            case NestedSliceExpression nestedSlice:
            {
                var items = new List<LangExpression> { nestedSlice.Target, nestedSlice.Start };
                if (nestedSlice.End is not null) items.Add(nestedSlice.End);
                if (nestedSlice.Step is not null) items.Add(nestedSlice.Step);
                var lowered = state.LowerSequence(items, prefix, forceHoistAllAwaits: true);
                var idx = 2;
                var end = nestedSlice.End is not null ? lowered[idx++] : null;
                var step = nestedSlice.Step is not null ? lowered[idx] : null;
                return new NestedSliceExpression(lowered[0], lowered[1], end, step, nestedSlice.Position);
            }

            case ListLangValue listVal:
            {
                var items = state.LowerSequence(listVal.Values, prefix, forceHoistAllAwaits: true);
                return new ListLangValue(items, position: listVal.Position);
            }

            case ArrayLangValue arrVal:
            {
                var items = state.LowerSequence(arrVal.Values, prefix, forceHoistAllAwaits: true);
                return new ArrayLangValue(items, position: arrVal.Position);
            }

            case SpreadElementExpression spread:
            {
                var loweredInner = state.LowerExpression(spread.Expression, prefix, hoistDirectAwait);
                return new SpreadElementExpression(loweredInner, spread.Position);
            }

            default:
                return expr;
        }
    }

    internal static LangExpression LowerSafeIndexAwait(this AsyncExpressionAwaitLowerer state, LangExpression targetExpr, LangExpression keyExpr,
        SourcePosition position, List<IOldLangTree> prefix)
    {
        var loweredTarget = state.LowerExpression(targetExpr, prefix, hoistDirectAwait: true);
        var targetTemp = state.HoistToTemp(loweredTarget, prefix);
        var resultId = state.CreateTempId(position);

        var keyStmts = new List<IOldLangTree>();
        var loweredKey = state.LowerExpression(keyExpr, keyStmts, hoistDirectAwait: true);
        keyStmts.Add(new SetStatement(resultId,
            new IndexExpression(targetTemp, loweredKey, position, isSafe: false), position));

        var nullValue = new ScalarLiteralExpression(LiteralSyntax.Null(position));
        var isNull = new Operation(null, LangTokenType.NullIdentityCheck, targetTemp, position);
        prefix.Add(new IfStatement(
            new IfChild(isNull,
                new BlockStatement([new SetStatement(resultId, nullValue, position)], position),
                position),
            [],
            new BlockStatement(keyStmts, position),
            position));
        return resultId;
    }
}
