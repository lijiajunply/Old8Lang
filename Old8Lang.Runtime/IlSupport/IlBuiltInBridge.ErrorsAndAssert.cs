using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

public static partial class IlBuiltInBridge
{
    public static object? InvokeErrorStatic(string owner, string method, object?[] arguments,
        KeyValuePair<string, object?>[] namedArguments, SourcePosition position)
    {
        if (Old8Lang.Error.Enhanced.LangErrorStaticApi.TryInvoke(owner, method, arguments, namedArguments,
                position, out var result))
        {
            return result;
        }

        throw new AttributeError(position, method, owner, isMethod: true);
    }

    public static object? ThrowInvalidOperation(string message, SourcePosition position) =>
        throw new InvalidOperationError(position, message);

    public static object? ThrowMethodNotFound(string className, string methodName, SourcePosition position) =>
        throw new MethodNotFoundError(position, methodName, className);

    public static object? ThrowAttributeError(string typeName, string memberName, SourcePosition position) =>
        throw new AttributeError(position, memberName, typeName);

    public static object? ThrowFieldNotDeclared(string className, string memberName, SourcePosition position) =>
        throw new FieldNotDeclaredError(new NullLangValue(position), memberName, className);

    public static object? InvokeAssert(string methodName, object?[] arguments, SourcePosition position)
    {
        return methodName switch
        {
            "Equal" or "AssertEqual" => IlFastBuiltIns.AssertEqual(
                arguments.Length > 0 ? arguments[0] : null,
                arguments.Length > 1 ? arguments[1] : null,
                arguments.Length > 2 ? Convert.ToString(arguments[2]) : null),
            "True" or "AssertTrue" => IlFastBuiltIns.AssertTrue(
                arguments.Length > 0 ? arguments[0] : null,
                arguments.Length > 1 ? Convert.ToString(arguments[1]) : null),
            "False" or "AssertFalse" => IlFastBuiltIns.AssertFalse(
                arguments.Length > 0 ? arguments[0] : null,
                arguments.Length > 1 ? Convert.ToString(arguments[1]) : null),
            "NotEqual" or "AssertNotEqual" => AssertNotEqual(arguments, position),
            "Null" or "AssertNull" => AssertNull(arguments),
            "NotNull" or "AssertNotNull" => AssertNotNull(arguments),
            "Contains" or "AssertContains" => AssertContains(arguments),
            "Greater" or "AssertGreater" => AssertCompare(arguments, static (a, b) => a > b, ">"),
            "GreaterOrEqual" or "AssertGreaterOrEqual" => AssertCompare(arguments, static (a, b) => a >= b, ">="),
            "Less" or "AssertLess" => AssertCompare(arguments, static (a, b) => a < b, "<"),
            "LessOrEqual" or "AssertLessOrEqual" => AssertCompare(arguments, static (a, b) => a <= b, "<="),
            _ => InvokeGlobal("Assert" + methodName, arguments, position)
        };
    }

    private static object? AssertNotEqual(object?[] arguments, SourcePosition position)
    {
        if (IlDynamicIntrinsics.Equal(arguments.ElementAtOrDefault(0), arguments.ElementAtOrDefault(1)))
        {
            throw new AssertionError(position, "期望值不相等但实际相等");
        }

        return VoidLangValue.Instance;
    }

    private static object? AssertNull(object?[] arguments)
    {
        if (!IlDynamicIntrinsics.IsNull(arguments.ElementAtOrDefault(0)))
        {
            throw new AssertionError(new SourcePosition(), "期望为 null 但实际不为 null");
        }

        return VoidLangValue.Instance;
    }

    private static object? AssertNotNull(object?[] arguments)
    {
        if (IlDynamicIntrinsics.IsNull(arguments.ElementAtOrDefault(0)))
        {
            throw new AssertionError(new SourcePosition(), "期望不为 null 但实际为 null");
        }

        return VoidLangValue.Instance;
    }

    private static object? AssertContains(object?[] arguments)
    {
        var text = IlDynamicIntrinsics.ToDisplayString(arguments.ElementAtOrDefault(0));
        var substring = IlDynamicIntrinsics.ToDisplayString(arguments.ElementAtOrDefault(1));
        if (!text.Contains(substring, StringComparison.Ordinal))
        {
            throw new AssertionError(new SourcePosition(), $"字符串 '{text}' 不包含 '{substring}'");
        }

        return VoidLangValue.Instance;
    }

    private static object? AssertCompare(object?[] arguments, Func<double, double, bool> predicate, string op)
    {
        var left = IlDynamicIntrinsics.ToDouble(arguments.ElementAtOrDefault(0));
        var right = IlDynamicIntrinsics.ToDouble(arguments.ElementAtOrDefault(1));
        if (!predicate(left, right))
        {
            throw new AssertionError(new SourcePosition(), $"断言失败: 期望 {left} {op} {right}");
        }

        return VoidLangValue.Instance;
    }
}
