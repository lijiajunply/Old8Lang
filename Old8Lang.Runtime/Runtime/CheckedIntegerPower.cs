namespace Old8Lang.Runtime;

/// <summary>对非负指数执行检查溢出的 32 位整数乘方。</summary>
public static class CheckedIntegerPower
{
    public static int Calculate(int value, int exponent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(exponent);
        var result = 1;
        while (exponent > 0)
        {
            if ((exponent & 1) != 0)
                result = checked(result * value);
            exponent >>= 1;
            if (exponent > 0)
                value = checked(value * value);
        }
        return result;
    }
}
