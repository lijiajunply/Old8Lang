using System.Collections;
using System.Text.RegularExpressions;
using Old8Lang.Error;
using System.Globalization;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Assert辅助类，提供 IL 模式下断言方法的实际实现
/// </summary>
/// <remarks>
/// 该类将被编译后的IL代码调用，提供与解释模式相同的断言功能。
/// 所有方法都是静态的，以便在IL代码中直接调用。
/// </remarks>
public static class AssertHelper
{
    /// <summary>
    /// 断言消息里的值统一按语言显示口径格式化（字符串带引号、bool 小写、集合展开）。
    /// IL 侧拿到的是原生 .NET 值，直接插值会得到「x」「True」「System.Object[]」，
    /// 与解释器使用 <c>LangValueType.ToString()</c> 的消息不一致。
    /// </summary>
    private static string Fmt(object? value) => VMValueFormatter.FormatValueForDisplay(value);

    private static void ThrowAssertionError(string message)
    {
        const string prefix = "断言失败: ";
        var stripped = message.StartsWith(prefix, StringComparison.Ordinal)
            ? message[prefix.Length..]
            : message;
        throw new AssertionError(new SourcePosition(), stripped);
    }
    /// <summary>
    /// 断言两个值相等（带消息）
    /// </summary>
    public static void AssertEqual(object expected, object actual, string? message = null)
    {
        if (!AreEqual(expected, actual))
        {
            var msg = message ?? $"断言失败: 期望值 '{Fmt(expected)}' 但实际为 '{Fmt(actual)}'";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 全局 Assert(actual, expected) 在 IL / VM 模式下的实现，语义与解释模式一致。
    /// </summary>
    public static void AssertValues(object? actual, object? expected)
    {
        if (!AreEqual(actual, expected))
        {
            ThrowAssertionError(
                $"期望 {VMValueFormatter.ToDisplayString(expected)}，但得到 {VMValueFormatter.ToDisplayString(actual)}");
        }
    }

    /// <summary>
    /// 断言两个值不相等（带消息）
    /// </summary>
    public static void AssertNotEqual(object notExpected, object actual, string? message = null)
    {
        if (AreEqual(notExpected, actual))
        {
            var msg = message ?? $"断言失败: 期望值不为 '{Fmt(notExpected)}' 但实际相等";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 断言条件为真（带消息）
    /// </summary>
    public static void AssertTrue(bool condition, string? message = null)
    {
        if (!condition)
        {
            var msg = message ?? "断言失败: 期望为 true 但实际为 false";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 断言条件为假（带消息）
    /// </summary>
    public static void AssertFalse(bool condition, string? message = null)
    {
        if (condition)
        {
            var msg = message ?? "断言失败: 期望为 false 但实际为 true";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 断言值为null（带消息）
    /// </summary>
    public static void AssertNull(object? value, string? message = null)
    {
        if (value is not null)
        {
            var msg = message ?? $"断言失败: 期望为 null 但实际为 '{Fmt(value)}'";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 断言值不为null（带消息）
    /// </summary>
    public static void AssertNotNull(object? value, string? message = null)
    {
        if (value is null)
        {
            var msg = message ?? "断言失败: 期望不为 null 但实际为 null";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 断言第一个值大于第二个值（带消息）
    /// </summary>
    public static void AssertGreater(object value, object other, string? message = null)
    {
        if (!TryCompare(value, other, out var compareResult) || compareResult <= 0)
        {
            var msg = message ?? $"断言失败: 期望 '{Fmt(value)}' > '{Fmt(other)}'";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 断言第一个值大于等于第二个值（带消息）
    /// </summary>
    public static void AssertGreaterOrEqual(object value, object other, string? message = null)
    {
        if (!TryCompare(value, other, out var compareResult) || compareResult < 0)
        {
            var msg = message ?? $"断言失败: 期望 '{Fmt(value)}' >= '{Fmt(other)}'";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 断言第一个值小于第二个值（带消息）
    /// </summary>
    public static void AssertLess(object value, object other, string? message = null)
    {
        if (!TryCompare(value, other, out var compareResult) || compareResult >= 0)
        {
            var msg = message ?? $"断言失败: 期望 '{Fmt(value)}' < '{Fmt(other)}'";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 断言第一个值小于等于第二个值（带消息）
    /// </summary>
    public static void AssertLessOrEqual(object value, object other, string? message = null)
    {
        if (!TryCompare(value, other, out var compareResult) || compareResult > 0)
        {
            var msg = message ?? $"断言失败: 期望 '{Fmt(value)}' <= '{Fmt(other)}'";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 断言字符串包含子串（带消息）
    /// </summary>
    public static void AssertContains(string text, string substring, string? message = null)
    {
        if (!text.Contains(substring))
        {
            var msg = message ?? $"断言失败: 字符串 '{text}' 不包含 '{substring}'";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 断言字符串不包含子串（带消息）
    /// </summary>
    public static void AssertNotContains(string text, string substring, string? message = null)
    {
        if (text.Contains(substring))
        {
            var msg = message ?? $"断言失败: 字符串 '{text}' 包含 '{substring}'";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 断言字符串以指定前缀开头（带消息）
    /// </summary>
    public static void AssertStartsWith(string text, string prefix, string? message = null)
    {
        if (!text.StartsWith(prefix))
        {
            var msg = message ?? $"断言失败: 字符串 '{text}' 不以 '{prefix}' 开头";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 断言字符串以指定后缀结尾（带消息）
    /// </summary>
    public static void AssertEndsWith(string text, string suffix, string? message = null)
    {
        if (!text.EndsWith(suffix))
        {
            var msg = message ?? $"断言失败: 字符串 '{text}' 不以 '{suffix}' 结尾";
            ThrowAssertionError(msg);
        }
    }

    public static void AssertMatches(string text, string pattern, string? message = null)
    {
        if (!Regex.IsMatch(text, pattern))
        {
            var msg = message ?? $"断言失败: 字符串 '{text}' 不匹配模式 '{pattern}'";
            ThrowAssertionError(msg);
        }
    }

    public static void AssertContainsItem(object? collection, object? item, string? message = null)
    {
        if (collection is not IEnumerable enumerable || collection is string)
        {
            throw new TypeError(new AST.Expression.Value.NullLangValue(), "collection", ReflectionHelper.TypeOf(collection).Value ?? "unknown");
        }

        foreach (var element in enumerable)
        {
            if (AreEqual(element, item))
            {
                return;
            }
        }

        var msg = message ?? $"断言失败: 集合不包含元素 '{Fmt(item)}'";
        ThrowAssertionError(msg);
    }

    public static void AssertNotContainsItem(object? collection, object? item, string? message = null)
    {
        if (collection is not IEnumerable enumerable || collection is string)
        {
            throw new TypeError(new AST.Expression.Value.NullLangValue(), "collection", ReflectionHelper.TypeOf(collection).Value ?? "unknown");
        }

        foreach (var element in enumerable)
        {
            if (AreEqual(element, item))
            {
                var msg = message ?? $"断言失败: 集合包含元素 '{Fmt(item)}'";
                ThrowAssertionError(msg);
            }
        }
    }

    public static void AssertEmpty(object? collection, string? message = null)
    {
        if (collection is not IEnumerable enumerable || collection is string)
        {
            throw new TypeError(new AST.Expression.Value.NullLangValue(), "collection", ReflectionHelper.TypeOf(collection).Value ?? "unknown");
        }

        var enumerator = enumerable.GetEnumerator();
        using var enumeratorDisposable = enumerator as IDisposable;
        if (enumerator.MoveNext())
        {
            var msg = message ?? "断言失败: 集合不为空";
            ThrowAssertionError(msg);
        }
    }

    public static void AssertNotEmpty(object? collection, string? message = null)
    {
        if (collection is not IEnumerable enumerable || collection is string)
        {
            throw new TypeError(new AST.Expression.Value.NullLangValue(), "collection", ReflectionHelper.TypeOf(collection).Value ?? "unknown");
        }

        var enumerator = enumerable.GetEnumerator();
        using var enumeratorDisposable = enumerator as IDisposable;
        if (!enumerator.MoveNext())
        {
            var msg = message ?? "断言失败: 集合为空";
            ThrowAssertionError(msg);
        }
    }

    public static void AssertLength(object? collection, int expectedLength, string? message = null)
    {
        if (collection is not IEnumerable enumerable || collection is string)
        {
            throw new TypeError(new AST.Expression.Value.NullLangValue(), "collection", ReflectionHelper.TypeOf(collection).Value ?? "unknown");
        }

        var count = 0;
        foreach (var _ in enumerable)
        {
            count++;
        }

        if (count != expectedLength)
        {
            var msg = message ?? $"断言失败: 期望集合长度为 {expectedLength} 但实际为 {count}";
            ThrowAssertionError(msg);
        }
    }

    public static void AssertThrows(object? action, string? message = null)
    {
        var threw = false;
        try
        {
            InvokeAction(action);
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            threw = true;
        }

        if (!threw)
        {
            var msg = message ?? "断言失败: 期望抛出异常但未抛出";
            ThrowAssertionError(msg);
        }
    }

    public static void AssertNotThrows(object? action, string? message = null)
    {
        try
        {
            InvokeAction(action);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            var actualEx = ex is System.Reflection.TargetInvocationException { InnerException: not null } tie
                ? tie.InnerException!
                : ex;
            var msg = message ?? $"断言失败: 期望不抛出异常但抛出了 {actualEx.GetType().Name}: {actualEx.Message}";
            ThrowAssertionError(msg);
        }
    }

    public static void AssertInstanceOf(object? obj, string expectedType, string? message = null)
    {
        var actualType = ReflectionHelper.TypeOf(obj).Value;
        if (actualType != expectedType)
        {
            var msg = message ?? $"断言失败: 期望类型为 '{expectedType}' 但实际为 '{actualType}'";
            ThrowAssertionError(msg);
        }
    }

    public static void AssertNotInstanceOf(object? obj, string unexpectedType, string? message = null)
    {
        var actualType = ReflectionHelper.TypeOf(obj).Value;
        if (actualType == unexpectedType)
        {
            var msg = message ?? $"断言失败: 期望类型不为 '{unexpectedType}' 但实际为该类型";
            ThrowAssertionError(msg);
        }
    }

    private static void InvokeAction(object? action)
    {
        if (action is Delegate del)
        {
            del.DynamicInvoke();
            return;
        }

        if (action is AST.Expression.Value.FuncLangValue func)
        {
            func.Run(new Interpreter.VariateManager(), []);
            return;
        }

        throw new TypeError(new AST.Expression.Value.NullLangValue(), "function", ReflectionHelper.TypeOf(action).Value ?? "unknown");
    }

    #region 私有辅助方法

    /// <summary>
    /// 比较两个对象是否相等
    /// </summary>
    private static bool AreEqual(object? a, object? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;

        // 比较前把语言值解包成原生值（列表元素可能是 IntLangValue/StringLangValue）。
        // 解包可能「原地返回」（例如 TypeLangValue 代表类型本身，没有更原生的一层），
        // 直接递归会无限自调用导致栈溢出，因此解包结果与输入是同一对象时继续按 ToString 比较。
        if (a is AST.Expression.LangValueType leftLangValue)
        {
            var unwrapped = InstanceMethods.Core.IlValueBridge.Unwrap(leftLangValue);
            if (!ReferenceEquals(unwrapped, a))
            {
                return AreEqual(unwrapped, b);
            }
        }

        if (b is AST.Expression.LangValueType rightLangValue)
        {
            var unwrapped = InstanceMethods.Core.IlValueBridge.Unwrap(rightLangValue);
            if (!ReferenceEquals(unwrapped, b))
            {
                return AreEqual(a, unwrapped);
            }
        }

        // 处理字符串比较
        if (a is string strA && b is string strB)
            return strA == strB;

        // 数值比较：IL 侧局部变量可能是 int/long，VM 侧整数以 int/long 原生值出栈。
        // 整数按精确值比较，避免经 double 转换丢失 2^53 以上的精度。
        if (IsIntegral(a) && IsIntegral(b))
            return Convert.ToInt64(a) == Convert.ToInt64(b);

        if (IsNumeric(a) && IsNumeric(b))
            return Math.Abs(Convert.ToDouble(a, CultureInfo.InvariantCulture) - Convert.ToDouble(b, CultureInfo.InvariantCulture)) < 1e-10;

        // 处理布尔比较
        if (a is bool boolA && b is bool boolB)
            return boolA == boolB;

        // 集合按元素比较：解释模式的 list 与 array 相等语义，VM 的 List<object?> 也走这里。
        // 两侧同为 List 时同样逐元素比较，否则默认的 ToString 比较会把任意两个 List 判为相等。
        if (a is IList listA && b is IList listB &&
            a is not IDictionary && b is not IDictionary)
        {
            if (listA.Count != listB.Count)
            {
                return false;
            }

            for (var index = 0; index < listA.Count; index++)
            {
                if (!AreEqual(listA[index], listB[index]))
                {
                    return false;
                }
            }

            return true;
        }

        // 默认使用ToString比较
        return a.ToString() == b.ToString();
    }

    private static bool IsIntegral(object value) =>
        value is int or long or short or byte or sbyte or ushort or uint;

    private static bool IsNumeric(object value) =>
        IsIntegral(value) || value is double or float or decimal;

    /// <summary>
    /// 尝试比较两个值，返回比较结果
    /// </summary>
    private static bool TryCompare(object a, object b, out int result)
    {
        result = 0;

        // 处理数值比较
        if (a is int intA)
        {
            if (b is int intB)
            {
                result = intA.CompareTo(intB);
                return true;
            }

            if (b is double doubleB)
            {
                result = intA.CompareTo(doubleB);
                return true;
            }
        }

        if (a is double doubleA)
        {
            if (b is int intB)
            {
                result = doubleA.CompareTo(intB);
                return true;
            }

            if (b is double doubleB)
            {
                result = doubleA.CompareTo(doubleB);
                return true;
            }
        }

        // 处理字符串比较
        if (a is string strA && b is string strB)
        {
            result = string.Compare(strA, strB, StringComparison.Ordinal);
            return true;
        }

        return false;
    }

    #endregion
}