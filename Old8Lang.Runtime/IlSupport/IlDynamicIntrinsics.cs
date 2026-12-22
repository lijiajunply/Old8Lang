using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译代码的动态语义原语（R0 先提供最小算术入口，R1 扩展完整运算符与集合语义）。
/// 所有动态分派均留在 Old8Lang.Runtime，不生成 C# dynamic。
/// </summary>
public static class IlDynamicIntrinsics
{
    public static object? Add(object? left, object? right, SourcePosition position = default)
    {
        if (left is int leftInt && right is int rightInt)
        {
            return leftInt + rightInt;
        }

        if (left is double || right is double)
        {
            return ToDouble(left, position) + ToDouble(right, position);
        }

        if (left is string || right is string)
        {
            return ToDisplayString(left) + ToDisplayString(right);
        }

        throw new TypeError(position, "无法对给定类型执行加法");
    }

    public static double ToDouble(object? value, SourcePosition position = default) => value switch
    {
        int intValue => intValue,
        double doubleValue => doubleValue,
        float floatValue => floatValue,
        long longValue => longValue,
        short shortValue => shortValue,
        byte byteValue => byteValue,
        _ => throw new TypeError(position, "期望数值类型")
    };

    public static string ToDisplayString(object? value) =>
        VMValueFormatter.ToDisplayString(value);
}
