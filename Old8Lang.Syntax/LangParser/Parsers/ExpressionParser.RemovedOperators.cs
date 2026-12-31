using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.LangParser.Core;

namespace Old8Lang.LangParser.Parsers;

public partial class ExpressionParser
{
    // 逻辑表达式
    public LangExpression ParseBoolOpera() => ParseLogicalLevel(1);

    private LangExpression ParseLogicalLevel(int minimumPrecedence)
    {
        var left = ParseBinaryExpression();

        while (LogicalPrecedence(CurrentToken.Type) is var precedence && precedence >= minimumPrecedence)
        {
            var operatorToken = CurrentToken;
            var position = CreateSourcePosition(operatorToken);
            if (operatorToken.Value is "&&" or "||")
            {
                throw CreateSyntaxError(position, operatorToken.Value,
                    $"逻辑运算符 '{operatorToken.Value}' 已移除，请改用 '{(operatorToken.Value == "&&" ? "and" : "or")}'");
            }
            Expect(operatorToken.Type);
            var right = ParseLogicalLevel(precedence + 1);
            left = new Operation(left, operatorToken.Type, right, position);
        }

        return left;
    }

    private static int LogicalPrecedence(LangTokenType type) => type switch
    {
        LangTokenType.Or => 1,
        LangTokenType.Xor => 2,
        LangTokenType.And => 3,
        _ => 0
    };

    private void RejectRemovedNot(LangToken operatorToken, SourcePosition position)
    {
        if (operatorToken.Type == LangTokenType.Exclamation)
        {
            throw CreateSyntaxError(position, operatorToken.Value,
                "逻辑非 '!' 已移除，请改用 'not'");
        }
    }
}
