using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.LangParser.Core;

namespace Old8Lang.LangParser.Parsers;

public partial class ExpressionParser
{
    // 逻辑表达式
    public LangExpression ParseBoolOpera()
    {
        var left = ParseBinaryExpression();

        while (CurrentToken.Type is LangTokenType.And or LangTokenType.Or or
               LangTokenType.Xor)
        {
            var operatorToken = CurrentToken;
            var position = CreateSourcePosition(operatorToken);
            if (operatorToken.Value is "&&" or "||")
            {
                throw CreateSyntaxError(position, operatorToken.Value,
                    $"逻辑运算符 '{operatorToken.Value}' 已移除，请改用 '{(operatorToken.Value == "&&" ? "and" : "or")}'");
            }
            Expect(operatorToken.Type);
            var right = ParseBinaryExpression();
            left = new Operation(left, operatorToken.Type, right, position);
        }

        return left;
    }

    private void RejectRemovedNot(LangToken operatorToken, SourcePosition position)
    {
        if (operatorToken.Type == LangTokenType.Exclamation)
        {
            throw CreateSyntaxError(position, operatorToken.Value,
                "逻辑非 '!' 已移除，请改用 'not'");
        }
    }
}
