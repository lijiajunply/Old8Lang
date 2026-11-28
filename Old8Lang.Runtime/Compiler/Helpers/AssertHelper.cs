using System.Collections;
using System.Text.RegularExpressions;
using Old8Lang.Error;
using Old8Lang.Runtime;

namespace Old8Lang.Compiler.Helpers;

/// <summary>
/// Assert辅助类，提供 IL 模式下断言方法的实际实现
/// </summary>
/// <remarks>
/// 该类将被编译后的IL代码调用，提供与解释模式相同的断言功能。
/// 所有方法都是静态的，以便在IL代码中直接调用。
/// </remarks>
public static class AssertHelper
{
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
            var msg = message ?? $"断言失败: 期望值 '{expected}' 但实际为 '{actual}'";
            ThrowAssertionError(msg);
        }
    }

    /// <summary>
    /// 断言两个值不相等（带消息）
    /// </summary>
    public static void AssertNotEqual(object notExpected, object actual, string? message = null)
    {
        if (AreEqual(notExpected, actual))
        {
            var msg = message ?? $"断言失败: 期望值不为 '{notExpected}' 但实际相等";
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
            var msg = message ?? $"断言失败: 期望为 null 但实际为 '{value}'";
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
            var msg = message ?? $"断言失败: 期望 '{value}' > '{other}'";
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
            var msg = message ?? $"断言失败: 期望 '{value}' >= '{other}'";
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
            var msg = message ?? $"断言失败: 期望 '{value}' < '{other}'";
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
            var msg = message ?? $"断言失败: 期望 '{value}' <= '{other}'";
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

        var msg = message ?? $"断言失败: 集合不包含元素 '{item}'";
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
                var msg = message ?? $"断言失败: 集合包含元素 '{item}'";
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
        catch (Exception)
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
        catch (Exception ex)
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

        // 比较前把语言值解包成原生值（列表元素可能是 IntLangValue/StringLangValue）
        if (a is AST.Expression.LangValueType leftLangValue)
        {
            return AreEqual(InstanceMethods.Core.IlValueBridge.Unwrap(leftLangValue), b);
        }

        if (b is AST.Expression.LangValueType rightLangValue)
        {
            return AreEqual(a, InstanceMethods.Core.IlValueBridge.Unwrap(rightLangValue));
        }

        // 处理字符串比较
        if (a is string strA && b is string strB)
            return strA == strB;

        // 处理数值比较
        if (a is int intA && b is int intB)
            return intA == intB;

        if (a is double doubleA && b is double doubleB)
            return Math.Abs(doubleA - doubleB) < 1e-10;

        if (a is double doubleA2 && b is int intB2)
            return Math.Abs(doubleA2 - intB2) < 1e-10;

        if (a is int intA2 && b is double doubleB2)
            return Math.Abs(intA2 - doubleB2) < 1e-10;

        // 处理布尔比较
        if (a is bool boolA && b is bool boolB)
            return boolA == boolB;

        // 列表/数组按元素比较（解释器/VM 的 Assert.Equal 把 list 与 array 视为相等）。
        // 仅限「有一侧是数组」：同为 List 时沿用原有的 ToString 比较，
        // 避免把 Sort 等集合行为的跨模式差异混进断言层。
        if ((a is Array || b is Array) &&
            a is System.Collections.IList listA && b is System.Collections.IList listB &&
            a is not System.Collections.IDictionary && b is not System.Collections.IDictionary)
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