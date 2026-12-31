using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>高频内置函数/断言的零反射快速实现。</summary>
public static class IlFastBuiltIns
{
    public static object? PrintLine()
    {
        ExecutionOutput.WriteLine(string.Empty);
        return VoidLangValue.Instance;
    }

    public static object? PrintLine(object? value)
    {
        ExecutionOutput.WriteLine(VMValueFormatter.ToDisplayString(value));
        return VoidLangValue.Instance;
    }

    public static object? Print(object? value)
    {
        ExecutionOutput.Write(VMValueFormatter.ToDisplayString(value));
        return VoidLangValue.Instance;
    }

    public static int Len(object? value)
    {
        return value switch
        {
            null => throw new TypeError(new SourcePosition(), "list/string/dict", "null",
                "Len 需要列表、字符串、字典或集合类型"),
            string text => text.Length,
            Array array => array.Length,
            System.Collections.ICollection collection => collection.Count,
            ILangList list => list.GetLength(),
            LangValueType langValue when langValue is ILangList list => list.GetLength(),
            LangValueType langValue => throw new TypeError(new SourcePosition(), "list/string/dict",
                langValue.TypeToString(), "Len 需要列表、字符串、字典或集合类型"),
            _ => throw new TypeError(new SourcePosition(), "list/string/dict",
                value.GetType().Name, "Len 需要列表、字符串、字典或集合类型")
        };
    }

    public static object? TypeOf(object? value) =>
        new Old8Lang.AST.Expression.Value.TypeLangValue(VMReflectionHelper.DescribeValueType(value));

    public static object? ToList(object? value) => NativeLazySequenceRuntime.ToList(value);

    public static string ToStr(object? value) => IlDynamicIntrinsics.ToDisplayString(value);

    public static object? AssertEqual(object? expected, object? actual, string? message = null)
    {
        if (!IlDynamicIntrinsics.Equal(expected, actual))
        {
            var text = message ?? $"断言失败: 期望值 '{VMValueFormatter.FormatValueForDisplay(expected)}' 但实际为 '{VMValueFormatter.FormatValueForDisplay(actual)}'";
            throw new AssertionError(new SourcePosition(), text.StartsWith("断言失败: ", StringComparison.Ordinal)
                ? text["断言失败: ".Length..]
                : text);
        }

        return VoidLangValue.Instance;
    }

    public static object? AssertTrue(object? condition, string? message = null)
    {
        if (!IlDynamicIntrinsics.RequireConditionBool(condition))
        {
            throw new AssertionError(new SourcePosition(), message ?? "期望为 true 但实际为 false");
        }

        return VoidLangValue.Instance;
    }

    public static object? AssertFalse(object? condition, string? message = null)
    {
        if (IlDynamicIntrinsics.RequireConditionBool(condition))
        {
            throw new AssertionError(new SourcePosition(), message ?? "期望为 false 但实际为 true");
        }

        return VoidLangValue.Instance;
    }
}
