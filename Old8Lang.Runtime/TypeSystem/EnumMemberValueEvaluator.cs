using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 枚举成员显式赋值的整型常量求值：支持整数字面量、一元正负与常见整型二元运算。
/// </summary>
public static class EnumMemberValueEvaluator
{
    public static bool TryEvaluate(LangExpression? expression, out int value)
    {
        value = 0;
        switch (expression)
        {
            case ScalarLiteralExpression { Kind: LiteralKind.Int, LiteralValue: int literalValue }:
                value = literalValue;
                return true;
            case Operation operation:
                return TryEvaluateOperation(operation, out value);
            default:
                return false;
        }
    }

    private static bool TryEvaluateOperation(Operation operation, out int value)
    {
        value = 0;

        if (operation.Left is null)
        {
            if (operation.Right is null || !TryEvaluate(operation.Right, out var unaryOperand))
            {
                return false;
            }

            switch (operation.Opera)
            {
                case LangTokenType.Plus:
                    value = unaryOperand;
                    return true;
                case LangTokenType.Minus:
                    value = unchecked(-unaryOperand);
                    return true;
                default:
                    return false;
            }
        }

        if (operation.Right is null ||
            !TryEvaluate(operation.Left, out var left) ||
            !TryEvaluate(operation.Right, out var right))
        {
            return false;
        }

        switch (operation.Opera)
        {
            case LangTokenType.Plus:
                value = unchecked(left + right);
                return true;
            case LangTokenType.Minus:
                value = unchecked(left - right);
                return true;
            case LangTokenType.Star:
                value = unchecked(left * right);
                return true;
            case LangTokenType.Slash:
                if (right == 0) return false;
                value = left / right;
                return true;
            case LangTokenType.Percent:
                if (right == 0) return false;
                value = left % right;
                return true;
            case LangTokenType.Caret:
                value = unchecked((int)Math.Pow(left, right));
                return true;
            case LangTokenType.Ampersand:
                value = left & right;
                return true;
            case LangTokenType.Pipe:
                value = left | right;
                return true;
            default:
                return false;
        }
    }
}
