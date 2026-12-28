using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Execution;

/// <summary>把 <c>target &lt;- expr?</c> 降为只含既有语法节点的等价语句块，统一三后端清理与分支语义。</summary>
public static class ResultPropagationLowering
{
    private static int _counter;

    public static IReadOnlyList<OldStatement> Lower(SetStatement assignment, ResultPropagationExpression propagation,
        string? targetReturnType, SourcePosition position, bool targetIsBuiltinResult = true)
    {
        var pos = propagation.Position.Line > 0 ? propagation.Position : position;
        var targetArguments = ResultPropagationRuntime.ParseTargetTypeArguments(
            targetReturnType, pos, targetIsBuiltinResult);
        if (assignment.Id is not { } target || target.IdName == "_" || assignment.LeftExpression is not null ||
            assignment.DestructuringPattern is not null)
        {
            throw new TypeError(position, "单个局部变量", "复杂赋值目标",
                "Result 后缀传播只允许写入单个局部变量");
        }

        var id = Interlocked.Increment(ref _counter);
        var tmpName = $"<>__o8_result_propagation_value_{id}";
        var isErrName = $"<>__o8_result_propagation_is_err_{id}";
        var errName = $"<>__o8_result_propagation_err_{id}";
        var tmpId = new LangId(tmpName, position: pos);
        var isErrId = new LangId(isErrName, position: pos);
        var errId = new LangId(errName, position: pos);

        var validate = new ResultValidationExpression(propagation.Operand, targetReturnType ?? string.Empty, pos);
        var bindValue = new SetStatement(tmpId, validate, pos);

        var okWildcard = new StructuralUnionPattern("Result", "Ok",
            [new StructuralWildcardPattern(pos)], pos);
        var errWildcard = new StructuralUnionPattern("Result", "Err",
            [new StructuralWildcardPattern(pos)], pos);
        var okBindingName = $"<>__o8_result_propagation_ok_{id}";
        var errBindingName = $"<>__o8_result_propagation_err_value_{id}";
        var errBindingPattern = new StructuralUnionPattern("Result", "Err",
            [new StructuralBindingPattern(errBindingName, pos)], pos);
        var okBindingPattern = new StructuralUnionPattern("Result", "Ok",
            [new StructuralBindingPattern(okBindingName, pos)], pos);

        var isErrSwitch = new MatchExpression(tmpId,
        [
            new MatchCase(okWildcard, new ScalarLiteralExpression(LiteralSyntax.Bool(false, pos))),
            new MatchCase(errWildcard, new ScalarLiteralExpression(LiteralSyntax.Bool(true, pos)))
        ], pos, isSwitchSyntax: true);
        var setErrFlag = new SetStatement(isErrId, isErrSwitch, pos);

        var extractErr = new MatchExpression(tmpId,
        [
            new MatchCase(okWildcard, new ScalarLiteralExpression(LiteralSyntax.Null(pos))),
            new MatchCase(errBindingPattern, new LangId(errBindingName, position: pos))
        ], pos, isSwitchSyntax: true);
        var setErrorValue = new SetStatement(errId, extractErr, pos);

        var resultErr = new Operation(
            new GenericInstanceExpression(new LangId("Result", position: pos),
                [.. targetArguments], pos),
            LangTokenType.Dot,
            new Instance(new LangId("Err", position: pos), [errId], pos),
            pos);
        var earlyReturn = new ReturnStatement(resultErr, pos);
        var errorBlock = new BlockStatement(new List<IOldLangTree> { setErrorValue, earlyReturn }, pos);
        var ifError = new IfStatement(new IfChild(isErrId, errorBlock, pos), [], null, pos);

        var extractOk = new MatchExpression(tmpId,
        [
            new MatchCase(okBindingPattern, new LangId(okBindingName, position: pos)),
            new MatchCase(errWildcard, new ScalarLiteralExpression(LiteralSyntax.Null(pos)))
        ], pos, isSwitchSyntax: true);
        var writeTarget = new SetStatement(target, extractOk, target.Position);

        return [bindValue, setErrFlag, ifError, writeTarget];
    }
}
