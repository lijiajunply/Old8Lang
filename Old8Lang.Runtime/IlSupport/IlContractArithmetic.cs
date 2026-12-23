using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>IL 规约谓词的受限检查算术：32 位整数，溢出抛 OverflowException 由子句检查转为规约失败。</summary>
public static class IlContractArithmetic
{
    public static int Add(object? left, object? right) => Checked((long)ToInt(left) + ToInt(right));
    public static int Subtract(object? left, object? right) => Checked((long)ToInt(left) - ToInt(right));
    public static int Multiply(object? left, object? right) => Checked((long)ToInt(left) * ToInt(right));
    public static int Negate(object? value)
    {
        var operand = ToInt(value);
        if (operand == int.MinValue)
            throw new OverflowException("整数算术运算溢出");
        return -operand;
    }

    private static int ToInt(object? value) => value switch
    {
        int integer => integer,
        Old8Lang.AST.Expression.Value.IntLangValue intValue => intValue.Value,
        _ => throw new TypeError(new SourcePosition(), "int", value?.GetType().Name ?? "null",
            "规约算术只支持 32 位 int")
    };

    private static int Checked(long result)
    {
        if (result is < int.MinValue or > int.MaxValue)
            throw new OverflowException("整数算术运算溢出");
        return (int)result;
    }
}
