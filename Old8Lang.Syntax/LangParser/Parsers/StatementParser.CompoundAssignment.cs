using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// 语句级复合赋值：??&lt; 与 +&lt; -&lt; *&lt; /&lt; %&lt;。
/// 将可写目标拆成先求值接收者/键并读取一次旧值，再按需计算右值、执行运算并写回。
/// </summary>
public partial class StatementParser
{
    private static int _compoundAssignmentTempCounter;

    private static bool IsCompoundAssignmentToken(LangTokenType type) =>
        type is LangTokenType.NullishCoalescingAssignment
            or LangTokenType.PlusAssignment
            or LangTokenType.MinusAssignment
            or LangTokenType.StarAssignment
            or LangTokenType.SlashAssignment
            or LangTokenType.PercentAssignment;

    private static int InterlockedIncrementTempCounter() =>
        System.Threading.Interlocked.Increment(ref _compoundAssignmentTempCounter);

    public OldStatement ParseCompoundAssignment(LangExpression leftExpr)
    {
        var opToken = CurrentToken;
        var opPosition = CreateSourcePosition(opToken);
        if (!IsCompoundAssignmentToken(opToken.Type))
            throw CreateSyntaxError(opPosition, opToken.Value, "此处需要复合赋值运算符");

        Expect(opToken.Type);
        var rightExpr = expressionParser.ParseExpression();
        var position = leftExpr.Position.Line > 0 ? leftExpr.Position : opPosition;

        var statements = new List<IOldLangTree>();

        string NextTempName() => $"<>__o8_compound_{InterlockedIncrementTempCounter()}";

        LangId AddTemp(LangExpression expression)
        {
            var tempId = new LangId(NextTempName(), position: expression.Position);
            statements.Add(new SetStatement(tempId, expression, expression.Position));
            return tempId;
        }

        LangId NewId(LangId id) => new LangId(id.IdName, position: id.Position);

        LangExpression NewMemberAccess(LangExpression receiver, LangId member) =>
            new Operation(receiver, LangTokenType.Dot, new LangId(member.IdName, position: member.Position),
                position);

        // 变量目标
        if (leftExpr is LangId targetId)
        {
            if (targetId.IdName == "_")
                throw CreateSyntaxError(position, "_", "弃元 '_' 不能作为复合赋值的目标");

            ValidateCompoundTarget(leftExpr);

            var oldTemp = AddTemp(NewId(targetId));

            if (opToken.Type == LangTokenType.NullishCoalescingAssignment)
            {
                var resultTemp = AddTemp(NewId(oldTemp));
                var isNull = new Operation(null, LangTokenType.NullIdentityCheck, NewId(oldTemp), opPosition);
                statements.Add(new IfStatement(
                    new IfChild(isNull,
                        new BlockStatement([
                            new SetStatement(resultTemp, rightExpr, position),
                            new SetStatement(NewId(targetId), NewId(resultTemp), position)
                        ], position),
                        position),
                    [],
                    null,
                    position));
            }
            else
            {
                var computed = new Operation(NewId(oldTemp), ToBinaryOperator(opToken.Type), rightExpr, opPosition);
                statements.Add(new SetStatement(NewId(targetId), computed, position));
            }

            return new BlockStatement(statements, position, position);
        }

        // 普通成员目标：a.b 或 a.b.c
        if (leftExpr is Operation { Opera: LangTokenType.Dot, Left: { } memberReceiver, Right: LangId memberId })
        {
            ValidateCompoundTarget(leftExpr);
            ValidateCompoundReceiver(memberReceiver);

            var receiverExpr = IsStableReceiverExpression(memberReceiver) || IsDeclaredTypeOwner(memberReceiver)
                ? memberReceiver
                : AddTemp(memberReceiver);

            var oldTemp = AddTemp(NewMemberAccess(receiverExpr, memberId));

            if (opToken.Type == LangTokenType.NullishCoalescingAssignment)
            {
                var isNull = new Operation(null, LangTokenType.NullIdentityCheck, NewId(oldTemp), opPosition);
                var writeback = new SetStatement(NewMemberAccess(receiverExpr, memberId), rightExpr, position);
                statements.Add(new IfStatement(
                    new IfChild(isNull, new BlockStatement([writeback], position), position),
                    [],
                    null,
                    position));
            }
            else
            {
                var computed = new Operation(NewId(oldTemp), ToBinaryOperator(opToken.Type), rightExpr, opPosition);
                var writeback = new SetStatement(NewMemberAccess(receiverExpr, memberId), computed, position);
                statements.Add(writeback);
            }

            return new BlockStatement(statements, position, position);
        }

        // 单项索引目标：a[i] 或 receiver[i]
        LangExpression? indexReceiver = null;
        LangExpression? indexKey = null;
        if (leftExpr is IndexExpression { IsSafe: false } indexExpr)
        {
            ValidateCompoundTarget(leftExpr);
            ValidateCompoundReceiver(indexExpr.Target);
            indexReceiver = indexExpr.Target;
            indexKey = indexExpr.Key;
        }
        else if (leftExpr is NestedIndexExpression { IsSafe: false } nestedIndexExpr)
        {
            ValidateCompoundTarget(leftExpr);
            ValidateCompoundReceiver(nestedIndexExpr.Target);
            indexReceiver = nestedIndexExpr.Target;
            indexKey = nestedIndexExpr.Index;
        }

        if (indexReceiver is not null && indexKey is not null)
        {
            var receiverTemp = AddTemp(indexReceiver);
            var keyTemp = AddTemp(indexKey);
            var oldTemp = AddTemp(new IndexExpression(receiverTemp, NewId(keyTemp), position));

            if (opToken.Type == LangTokenType.NullishCoalescingAssignment)
            {
                var isNull = new Operation(null, LangTokenType.NullIdentityCheck, NewId(oldTemp), opPosition);
                var writeTarget = new IndexExpression(receiverTemp, NewId(keyTemp), position);
                var writeback = new SetStatement(writeTarget, rightExpr, position);
                statements.Add(new IfStatement(
                    new IfChild(isNull, new BlockStatement([writeback], position), position),
                    [],
                    null,
                    position));
            }
            else
            {
                var computed = new Operation(NewId(oldTemp), ToBinaryOperator(opToken.Type), rightExpr, opPosition);
                var writeTarget = new IndexExpression(receiverTemp, NewId(keyTemp), position);
                var writeback = new SetStatement(writeTarget, computed, position);
                statements.Add(writeback);
            }

            return new BlockStatement(statements, position, position);
        }

        throw CreateSyntaxError(position, opToken.Value,
            "复合赋值的左侧必须是已有变量、普通成员访问或单项索引");
    }

    private static bool IsStableReceiverExpression(LangExpression expression) =>
        expression is ThisExpression or SuperExpression;

    private bool IsDeclaredTypeOwner(LangExpression expression)
    {
        if (expression is not LangId { IdName: var name })
            return false;

        var tokens = context.Tokens;
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i].Type is LangTokenType.Class or LangTokenType.Mixin &&
                tokens[i + 1].Type == LangTokenType.Identifier &&
                tokens[i + 1].Value == name)
                return true;
        }

        return false;
    }

    private static LangTokenType ToBinaryOperator(LangTokenType compoundToken) => compoundToken switch
    {
        LangTokenType.PlusAssignment => LangTokenType.Plus,
        LangTokenType.MinusAssignment => LangTokenType.Minus,
        LangTokenType.StarAssignment => LangTokenType.Star,
        LangTokenType.SlashAssignment => LangTokenType.Slash,
        LangTokenType.PercentAssignment => LangTokenType.Percent,
        _ => throw new InvalidOperationException($"不是算术复合赋值运算符: {compoundToken}")
    };

    private void ValidateCompoundTarget(LangExpression target)
    {
        if (target is LangId { IdName: "_" })
            throw CreateSyntaxError(target.Position, "_", "弃元 '_' 不能作为复合赋值的目标");

        if (FindQuestionDotInAssignmentTarget(target) is { } questionDot)
            throw CreateQuestionDotAssignmentTargetError(questionDot);

        if (FindSafeIndexInAssignmentTarget(target) is { } safeIndex)
            throw CreateSyntaxError(safeIndex.Position, "?[",
                "安全索引 '?[' 不能作为赋值目标；它只用于读取，写入请使用普通索引 '['");

        if (FindSliceInCompoundTargetChain(target) is { } slice)
            throw CreateSyntaxError(slice.Position, "切片",
                "切片不能作为复合赋值目标；复合赋值只支持变量、普通成员或单项索引");

        if (target is NestedIndexExpression nestedIndex)
        {
            if (nestedIndex.Target is IndexExpression or NestedIndexExpression or NestedSliceExpression)
                throw CreateSyntaxError(nestedIndex.Position, "[",
                    "复合赋值只支持单项索引作为目标，不支持多级索引写入");
        }
    }

    private void ValidateCompoundReceiver(LangExpression receiver)
    {
        if (FindQuestionDotInAssignmentTarget(receiver) is { } questionDot)
            throw CreateQuestionDotAssignmentTargetError(questionDot);

        if (FindSafeIndexInAssignmentTarget(receiver) is { } safeIndex)
            throw CreateSyntaxError(safeIndex.Position, "?[",
                "安全索引 '?[' 不能作为赋值目标；它只用于读取，写入请使用普通索引 '['");

        if (FindSliceInCompoundTargetChain(receiver) is { } slice)
            throw CreateSyntaxError(slice.Position, "切片",
                "切片不能作为复合赋值目标；复合赋值只支持变量、普通成员或单项索引");
    }

    private static LangExpression? FindSliceInCompoundTargetChain(LangExpression target) => target switch
    {
        NestedSliceExpression slice => slice,
        SliceExpression slice => slice,
        IndexExpression index => FindSliceInCompoundTargetChain(index.Target),
        NestedIndexExpression index => FindSliceInCompoundTargetChain(index.Target),
        Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot, Left: { } chained } =>
            FindSliceInCompoundTargetChain(chained),
        FunctionCallExpression call => FindSliceInCompoundTargetChain(call.FunctionExpression),
        GenericInstanceExpression generic => FindSliceInCompoundTargetChain(generic.BaseExpression),
        _ => null
    };
}
