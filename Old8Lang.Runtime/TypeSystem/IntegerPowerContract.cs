using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 整数幂 <c>int ^ int</c> 的类型契约。
/// </summary>
/// <remarks>
/// 解释器的契约是按值判定：结果能表示为整数就是 <c>Int</c>，否则是 <c>Double</c>
/// （<c>2 ^ 3 = 8</c> 为 Int，<c>2 ^ -1 = 0.5</c> 为 Double）。
/// 静态编译只能在指数是常量时判定：非负常量指数的 Math.Pow 结果必为整数，按 int 生成；
/// 负常量指数可能得到小数，必须走动态语言值路径，由运行期按值的形态决定类型。
/// IL 的类型推断与 IL 生成共用本契约，避免两侧对同一表达式给出不同的静态类型。
/// 运行期才确定的指数（变量）沿用原有的 int 路径，负值截断问题见 changes/Todo.md。
/// </remarks>
public static class IntegerPowerContract
{
    /// <summary>
    /// 判断幂运算的整数指数是否为可静态求值的负常量。
    /// </summary>
    public static bool IsNegativeConstantInt(LangExpression? exponent) =>
        TryGetConstantInt(exponent, out var value) && value < 0;

    /// <summary>
    /// 尝试把指数表达式按整型字面量（含一元负号）求值。
    /// </summary>
    public static bool TryGetConstantInt(LangExpression? exponent, out int value)
    {
        switch (exponent)
        {
            case IntLangValue literal:
                value = literal.Value;
                return true;
            case ScalarLiteralExpression { Kind: LiteralKind.Int } scalar when TryConvertToInt(scalar.LiteralValue, out value):
                return true;
            case Operation { Opera: LangTokenType.Minus, Left: null } unary
                when TryGetConstantInt(unary.Right, out var inner) && inner != int.MinValue:
                value = -inner;
                return true;
            default:
                value = 0;
                return false;
        }
    }

    private static bool TryConvertToInt(object? literalValue, out int value)
    {
        switch (literalValue)
        {
            case int intValue:
                value = intValue;
                return true;
            case long longValue when longValue is >= int.MinValue and <= int.MaxValue:
                value = (int)longValue;
                return true;
            default:
                value = 0;
                return false;
        }
    }
}
