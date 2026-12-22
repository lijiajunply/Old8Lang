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
            "Assert" => AssertClassLangValue.InvokeFromIl(methodName, args, position),
            "Thread" => ThreadClassLangValue.InvokeFromIl(methodName, args, position),
            "TestRunner" => TestRunnerClassLangValue.InvokeFromIl(methodName, args, position),
            "Mock" => throw new Old8Exception("RUNTIME_ERROR",
                $"Mock.{methodName} 在 IL 模式不支持", position),
            "DateTime" => DateTimeClassLangValue.InvokeFromIl(methodName, args, position),
            "TimeSpan" => TimeSpanClassLangValue.InvokeFromIl(methodName, args, position),
            _ => throw new AttributeError(position, methodName, className, isMethod: true)
        };
        return result is Old8Lang.AST.Expression.Value.TupleLangValue
            ? result
            : IlValueBridge.Unwrap(result);
    }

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
