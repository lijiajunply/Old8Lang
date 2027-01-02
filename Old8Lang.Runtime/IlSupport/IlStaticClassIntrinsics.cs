using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>Roslyn 转译后端的静态类（Assert/Task/Thread/TestRunner/Mock/DateTime/TimeSpan）调用桥。</summary>
public static class IlStaticClassIntrinsics
{
    public static object? Invoke(
        string className,
        string methodName,
        object?[] positional,
        KeyValuePair<string, object?>[] named,
        SourcePosition position)
    {
        var ordered = Reorder(className, methodName, positional, named, position);
        var args = ordered.Select(static value => IlValueBridge.Wrap(value)).ToList();
        LangValueType result = className switch
        {
            "Assert" => InvokeAssert(methodName, args, position),
            "Thread" => ThreadClassLangValue.InvokeFromIl(methodName, args, position),
            "TestRunner" => TestRunnerClassLangValue.InvokeFromIl(methodName, args, position),
            "Mock" => throw new Old8Exception("RUNTIME_ERROR",
                $"Mock.{methodName} 在 IL 模式不支持", position),
            "DateTime" => TimeValueRuntime.InvokeDateTimeStatic(methodName, args, position),
            "TimeSpan" => TimeValueRuntime.InvokeTimeSpanStatic(methodName, args, position),
            "Bytes" => BytesLangValue.InvokeStatic(methodName, args, position),
            _ => throw new AttributeError(position, methodName, className, isMethod: true)
        };
        return result is Old8Lang.AST.Expression.Value.TupleLangValue
            ? result
            : IlValueBridge.Unwrap(result);
    }

    private static LangValueType InvokeAssert(string methodName, List<LangValueType> args, SourcePosition position) =>
        methodName switch
        {
            "AssertEqual" or "Equal" => AssertClassLangValue.AssertEqual(args, position),
            "AssertNotEqual" or "NotEqual" => AssertClassLangValue.AssertNotEqual(args, position),
            "AssertTrue" or "True" => AssertClassLangValue.AssertTrue(args, position),
            "AssertFalse" or "False" => AssertClassLangValue.AssertFalse(args, position),
            "AssertNull" or "Null" => AssertClassLangValue.AssertNull(args, position),
            "AssertNotNull" or "NotNull" => AssertClassLangValue.AssertNotNull(args, position),
            "AssertGreater" or "Greater" => AssertClassLangValue.AssertGreater(args, position),
            "AssertGreaterOrEqual" or "GreaterOrEqual" => AssertClassLangValue.AssertGreaterOrEqual(args, position),
            "AssertLess" or "Less" => AssertClassLangValue.AssertLess(args, position),
            "AssertLessOrEqual" or "LessOrEqual" => AssertClassLangValue.AssertLessOrEqual(args, position),
            "AssertContains" or "Contains" => AssertClassLangValue.AssertContains(args, position),
            "AssertNotContains" or "NotContains" => AssertClassLangValue.AssertNotContains(args, position),
            "AssertStartsWith" or "StartsWith" => AssertClassLangValue.AssertStartsWith(args, position),
            "AssertEndsWith" or "EndsWith" => AssertClassLangValue.AssertEndsWith(args, position),
            "AssertMatches" or "Matches" => AssertClassLangValue.AssertMatches(args, position),
            "AssertContainsItem" or "ContainsItem" => AssertClassLangValue.AssertContainsItem(args, position),
            "AssertNotContainsItem" or "NotContainsItem" => AssertClassLangValue.AssertNotContainsItem(args, position),
            "AssertEmpty" or "Empty" => AssertClassLangValue.AssertEmpty(args, position),
            "AssertNotEmpty" or "NotEmpty" => AssertClassLangValue.AssertNotEmpty(args, position),
            "AssertLength" or "Length" => AssertClassLangValue.AssertLength(args, position),
            "AssertThrows" or "Throws" => AssertClassLangValue.AssertThrows(args, position),
            "AssertNotThrows" or "NotThrows" => AssertClassLangValue.AssertNotThrows(args, position),
            "AssertInstanceOf" or "InstanceOf" => AssertClassLangValue.AssertInstanceOf(args, position),
            "AssertNotInstanceOf" or "NotInstanceOf" => AssertClassLangValue.AssertNotInstanceOf(args, position),
            _ => throw new AttributeError(position, methodName, "Assert", isMethod: true)
        };

    private static List<object?> Reorder(
        string className,
        string methodName,
        object?[] positional,
        KeyValuePair<string, object?>[] named,
        SourcePosition position)
    {
        if (named.Length == 0)
        {
            return [.. positional];
        }

        var namedPairs = named
            .Select(static pair => (pair.Key, (object?)pair.Value))
            .ToList();
        if (!StaticClassNamedArguments.TryReorder($"{className}.{methodName}", positional, namedPairs,
                null, out var ordered, out var error))
        {
            throw new ArgumentError(position, error);
        }

        return ordered;
    }
}
