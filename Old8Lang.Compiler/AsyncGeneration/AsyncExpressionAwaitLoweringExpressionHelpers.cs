using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;

namespace Old8Lang.AsyncGeneration;

/// <summary>异步 await 预降级的操作/序列降级与临时变量提升辅助。</summary>
internal static class AsyncExpressionAwaitLoweringExpressionHelpers
{
    internal static LangExpression LowerOperation(this AsyncExpressionAwaitLowerer state, Operation op, List<IOldLangTree> prefix)
    {
        // 空值合并：右侧含 await 时，右侧只能在左侧为 null 时求值。
        // 把右侧的 await 与前置求值提升放进 isnull 分支，保持短路、求值顺序与单次求值；
        // 左侧非 null 时分支不执行，?? 本身仍按语言 null 身份判断并返回左侧。
        // 纯标识符也必须存快照：右侧 await 期间绑定可能被改写，最终 ?? 不能再次读取该绑定。
        if (op.Opera == LangTokenType.NullishCoalescing &&
            op.Left is not null && op.Right is not null && AsyncExpressionAwaitLowerer.ContainsAwait(op.Right))
        {
            var loweredLeft = state.LowerExpression(op.Left, prefix, hoistDirectAwait: true);
            if (op.Left is LangId || !state.IsPureIdentifier(loweredLeft))
            {
                loweredLeft = state.HoistToTemp(loweredLeft, prefix);
            }

            var rightStmts = new List<IOldLangTree>();
            var loweredRight = state.LowerExpression(op.Right, rightStmts, hoistDirectAwait: true);
            var isNull = new Operation(null, LangTokenType.NullIdentityCheck, loweredLeft, op.Position);
            prefix.Add(new IfStatement(
                new IfChild(isNull, new BlockStatement(rightStmts, op.Position), op.Position),
                [],
                null,
                op.Position));
            return new Operation(loweredLeft, op.Opera, loweredRight, op.Position);
        }

        // 成员访问 / 方法调用：右侧是成员名或方法调用节点，不能把右侧整体提升为独立变量。
        // ?. 与 . 结构相同，非空分支的实参 await 仍需正常下沉。
        if (op.Opera is LangTokenType.Dot or LangTokenType.QuestionDot)
        {
            var rightHasAwait = AsyncExpressionAwaitLowerer.ContainsAwait(op.Right);
            var loweredLeft = op.Left is not null
                ? state.LowerExpression(op.Left, prefix, hoistDirectAwait: true)
                : null;
            // ?. 右侧含 await 时接收者必须存快照：实参求值期间绑定可能被改写，
            // 最终访问不能再次读取该绑定（纯标识符也要提升）。
            if (rightHasAwait && loweredLeft is not null &&
                (!state.IsPureIdentifier(loweredLeft) ||
                 (op.Opera == LangTokenType.QuestionDot && op.Left is LangId)))
            {
                loweredLeft = state.HoistToTemp(loweredLeft, prefix);
            }

            // ?. 右侧实参中的 await 只能在接收者非空时求值：
            // 把右侧提升放进接收者非空分支，?. 本身继续提供空短路。
            if (op.Opera == LangTokenType.QuestionDot && rightHasAwait &&
                loweredLeft is not null && op.Right is not null)
            {
                var safeRightStmts = new List<IOldLangTree>();
                var loweredSafeRight = state.LowerExpression(op.Right, safeRightStmts, hoistDirectAwait: false);
                var isNull = new Operation(null, LangTokenType.NullIdentityCheck, loweredLeft, op.Position);
                prefix.Add(new IfStatement(
                    new IfChild(isNull, new BlockStatement([], op.Position), op.Position),
                    [],
                    new BlockStatement(safeRightStmts, op.Position),
                    op.Position));
                return new Operation(loweredLeft, op.Opera, loweredSafeRight, op.Position);
            }

            var loweredRight = op.Right is not null
                ? state.LowerExpression(op.Right, prefix, hoistDirectAwait: false)
                : null;
            return new Operation(loweredLeft, op.Opera, loweredRight, op.Position);
        }

        // 短路逻辑运算符：右侧含 await 时展开为条件语句，避免误求值右侧
        if ((op.Opera == LangTokenType.And || op.Opera == LangTokenType.Or) &&
            op.Left is not null && op.Right is not null && AsyncExpressionAwaitLowerer.ContainsAwait(op.Right))
        {
            var resultId = state.CreateTempId(op.Position);
            var loweredLeft = state.LowerExpression(op.Left, prefix, hoistDirectAwait: true);
            prefix.Add(new SetStatement(resultId, loweredLeft, op.Left.Position));

            var rightStmts = new List<IOldLangTree>();
            var loweredRight = state.LowerExpression(op.Right, rightStmts, hoistDirectAwait: false);
            rightStmts.Add(new SetStatement(resultId, loweredRight, op.Right.Position));

            LangExpression cond = op.Opera == LangTokenType.And
                ? resultId
                : new Operation(null, LangTokenType.Exclamation, resultId, op.Position);
            prefix.Add(new IfStatement(
                new IfChild(cond, new BlockStatement(rightStmts, op.Position), op.Position),
                [],
                null,
                op.Position));
            return resultId;
        }

        // 一元运算符（Left 为 null）
        if (op.Left is null)
        {
            var loweredRight = op.Right is not null
                ? state.LowerExpression(op.Right, prefix, hoistDirectAwait: true)
                : null;
            return new Operation(null, op.Opera, loweredRight, op.Position);
        }

        // 二元运算符：若右侧含 await，则先把左侧求值结果保存到临时变量，再求值右侧 await
        var rightContainsAwait = AsyncExpressionAwaitLowerer.ContainsAwait(op.Right);
        var leftLowered = state.LowerExpression(op.Left, prefix, hoistDirectAwait: true);
        if (rightContainsAwait && !state.IsPureIdentifier(leftLowered))
        {
            leftLowered = state.HoistToTemp(leftLowered, prefix);
        }

        var rightLowered = op.Right is not null
            ? state.LowerExpression(op.Right, prefix, hoistDirectAwait: true)
            : null;
        return new Operation(leftLowered, op.Opera, rightLowered, op.Position);
    }

    internal static List<LangExpression> LowerSequence(this AsyncExpressionAwaitLowerer state, 
        IReadOnlyList<LangExpression> items,
        List<IOldLangTree> prefix,
        bool forceHoistAllAwaits)
    {
        var lastAwaitIndex = -1;
        for (var i = items.Count - 1; i >= 0; i--)
        {
            if (AsyncExpressionAwaitLowerer.ContainsAwait(items[i]))
            {
                lastAwaitIndex = i;
                break;
            }
        }

        var result = new List<LangExpression>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (i <= lastAwaitIndex)
            {
                if (item is SpreadElementExpression spread)
                {
                    // 展开元素不能被整体提升为临时变量（...expr 只在字面量构造中成立）。
                    // 来源含 await 时先把 await 提升到栈空位置；位于后续 await 之前时，
                    // 在当前槽位立即把来源复制成独立数组完成快照，后续改写不影响已展开内容。
                    var loweredInner = state.LowerExpression(spread.Expression, prefix, hoistDirectAwait: true);
                    LangExpression loweredSpread = new SpreadElementExpression(loweredInner, spread.Position);
                    if (i < lastAwaitIndex)
                    {
                        var copied = state.HoistToTemp(
                            new ArrayLiteralExpression([loweredSpread], spread.Position),
                            prefix);
                        loweredSpread = new SpreadElementExpression(copied, spread.Position);
                    }

                    result.Add(loweredSpread);
                    continue;
                }

                var lowered = state.LowerExpression(item, prefix, hoistDirectAwait: forceHoistAllAwaits || i < lastAwaitIndex);
                // 若后续项仍含 await 且当前项不是纯变量/字面量，提前求值保存到临时变量以保持从左到右求值顺序
                if (i < lastAwaitIndex && !state.IsPureIdentifier(lowered))
                {
                    lowered = state.HoistToTemp(lowered, prefix);
                }

                result.Add(lowered);
            }
            else
            {
                result.Add(item);
            }
        }

        return result;
    }

    internal static LangId HoistToTemp(this AsyncExpressionAwaitLowerer state, LangExpression expression, List<IOldLangTree> prefix)
    {
        var tempId = state.CreateTempId(expression.Position);
        prefix.Add(new SetStatement(tempId, expression, expression.Position));
        return tempId;
    }

    internal static LangId CreateTempId(this AsyncExpressionAwaitLowerer state, SourcePosition position)
    {
        return new LangId($"{AsyncExpressionAwaitLowerer.TempVariablePrefix}{state.TempCounter++}", position: position);
    }

    internal static bool IsPureIdentifier(this AsyncExpressionAwaitLowerer state, LangExpression expr)
    {
        return expr is LangId or ThisExpression or SuperExpression or ScalarLiteralExpression;
    }
}
