using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.TypeSystem;

/// <summary>函数类型 `(A, B) -> R` / `function&lt;A, B, R&gt;` 的签名解析与值匹配。</summary>
public static class FunctionTypeCompatibility
{
    internal readonly record struct Shape(
        IReadOnlyList<string> Parameters, string ReturnType, bool IsAsync, bool HasParamTypes, bool HasReturnType);

    /// <summary>注解本身（含可空、联合与分组括号形式）是否为箭头函数类型；容器实参中的箭头不算。</summary>
    public static bool IsArrowAnnotation(string? annotation)
    {
        if (annotation is null || !annotation.Contains("->", StringComparison.Ordinal)) return false;
        var depth = 0;
        for (var index = 0; index < annotation.Length; index++)
        {
            if (annotation[index] is '<' or '[') depth++;
            else if (annotation[index] == ']' || TypeTextSplitter.IsCloseAngle(annotation, index)) depth--;
            else if (depth == 0 && annotation[index] == '>') return true;
        }

        return false;
    }

    public static bool MatchesExpected(string? expectedType, LangValueType value)
    {
        if (value is Old8Lang.AST.Expression.Intermediates.NativeAnyLangValue native)
            return MatchesExpected(expectedType, native.InstanceObj);
        return MatchesExpected(expectedType, (object?)value);
    }

    public static bool MatchesExpected(string? expectedType, object? value)
    {
        var normalized = Normalize(expectedType);
        if (normalized.Length == 0 || normalized is "any" or "object" or "dynamic" or "void")
            return true;
        if (IsWholeNullableAnnotation(normalized))
        {
            if (IsNullValue(value)) return true;
            return MatchesExpected(normalized[..^1].Trim(), value);
        }

        var unionParts = TypeTextSplitter.SplitTopLevel(normalized, '|');
        if (unionParts.Count > 1)
            return unionParts.Any(part => MatchesExpected(part.Trim(), value));
        var intersectionParts = TypeTextSplitter.SplitTopLevel(normalized, '&');
        if (intersectionParts.Count > 1)
            return intersectionParts.All(part => MatchesExpected(part.Trim(), value));

        if (normalized.Equals("function", StringComparison.OrdinalIgnoreCase))
            return IsCallable(value);
        if (normalized.Equals("async_func", StringComparison.OrdinalIgnoreCase))
            return IsCallable(value) && IsAsyncCallable(value);
        if (!TryParseShape(normalized, out var expected))
            return false;
        return MatchesShape(expected, value);
    }

    internal static bool HasTopLevelArrow(string text)
    {
        text = StripWrappingParentheses(text.Trim());
        var angle = 0;
        var paren = 0;
        var bracket = 0;
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '<': angle++; break;
                case '>' when TypeTextSplitter.IsCloseAngle(text, i): angle = Math.Max(0, angle - 1); break;
                case '(': paren++; break;
                case ')': paren = Math.Max(0, paren - 1); break;
                case '[': bracket++; break;
                case ']': bracket = Math.Max(0, bracket - 1); break;
                case '-' when i + 1 < text.Length && text[i + 1] == '>' &&
                               angle == 0 && paren == 0 && bracket == 0:
                    return true;
            }
        }

        return false;
    }

    internal static bool IsWholeNullableAnnotation(string normalized) =>
        normalized.Length > 1 && normalized.EndsWith('?') && !HasTopLevelArrow(normalized);

    private static bool IsNullValue(object? value) =>
        value is null or NullLangValue or
            Old8Lang.AST.Expression.Intermediates.NativeAnyLangValue { InstanceObj: null };

    private static bool MatchesShape(Shape expected, object? value)
    {
        if (!TryDescribeValue(value, out var actual))
            return false;
        if (expected.IsAsync != actual.IsAsync)
            return false;
        if (expected.Parameters.Count != actual.Arity)
            return false;
        for (var i = 0; i < expected.Parameters.Count; i++)
        {
            var actualParam = actual.ParameterTypes is not null && i < actual.ParameterTypes.Count
                ? actual.ParameterTypes[i]
                : string.Empty;
            if (!AreAnnotationsCompatible(expected.Parameters[i], actualParam, unknownActualAllowed: true))
                return false;
        }

        return AreAnnotationsCompatible(expected.ReturnType, actual.ReturnType, unknownActualAllowed: true);
    }

    private readonly record struct ActualShape(
        int Arity, bool IsAsync, IReadOnlyList<string>? ParameterTypes, string? ReturnType);

    private static bool TryDescribeValue(object? value, out ActualShape shape)
    {
        shape = default;
        switch (value)
        {
            case IlCallableFuncLangValue wrapped:
                shape = new ActualShape(wrapped.Callable.ParameterNames.Length,
                    wrapped.Callable.IsAsync, wrapped.Callable.ParameterTypes, wrapped.Callable.ReturnType);
                return true;
            case FuncLangValue function:
                var parameterTypes = function.Ids?
                    .Select(static id => id.AssumptionType ?? string.Empty).ToList();
                shape = new ActualShape(function.Ids?.Count ?? 0, false,
                    parameterTypes, function.Id?.AssumptionType);
                return true;
            case AsyncFuncLangValue asyncFunction:
                shape = new ActualShape(asyncFunction.Ids?.Count ?? 0, true,
                    asyncFunction.Ids?.Select(static id => id.AssumptionType ?? string.Empty).ToList(),
                    asyncFunction.Id?.AssumptionType);
                return true;
            case IlCallable callable:
                shape = new ActualShape(callable.ParameterNames.Length, callable.IsAsync,
                    callable.ParameterTypes, callable.ReturnType);
                return true;
            case ClosureValue closure:
                return TryDescribeMetadata(closure.Function, out shape);
            case FunctionMetadata metadata:
                return TryDescribeMetadata(metadata, out shape);
            default:
                return false;
        }
    }

    private static bool TryDescribeMetadata(FunctionMetadata metadata, out ActualShape shape)
    {
        shape = new ActualShape(metadata.Parameters.Count, metadata.IsAsync,
            metadata.ParameterTypes, metadata.ReturnType);
        return !metadata.IsGenerator;
    }

    private static bool IsCallable(object? value) =>
        value is FuncLangValue or AsyncFuncLangValue or IlCallable or IlCallableFuncLangValue or
            ClosureValue or FunctionMetadata or Delegate;

    private static bool IsAsyncCallable(object? value) => value switch
    {
        AsyncFuncLangValue => true,
        IlCallable callable => callable.IsAsync,
        IlCallableFuncLangValue wrapped => wrapped.Callable.IsAsync,
        FunctionMetadata metadata => metadata.IsAsync,
        ClosureValue closure => closure.Function.IsAsync,
        _ => false
    };

    private static bool AreAnnotationsCompatible(string expected, string? actual, bool unknownActualAllowed)
    {
        var expectedText = Normalize(expected);
        var actualText = Normalize(actual);
        if (expectedText.Length == 0 || expectedText is "any" or "object" or "dynamic")
            return true;
        if (actualText.Length == 0)
            return unknownActualAllowed;
        if (actualText is "any" or "object" or "dynamic")
            return unknownActualAllowed;
        // 嵌套函数类型可能分别写成箭头与 function<...>，或带有不同的分组括号与空白，按结构比较。
        if (IsWholeNullableAnnotation(expectedText) == IsWholeNullableAnnotation(actualText) &&
            TryParseShape(expectedText, out var expectedShape) && TryParseShape(actualText, out var actualShape))
        {
            return expectedShape.IsAsync == actualShape.IsAsync &&
                   expectedShape.Parameters.Count == actualShape.Parameters.Count &&
                   expectedShape.Parameters.Zip(actualShape.Parameters).All(pair =>
                       AreAnnotationsCompatible(pair.First, pair.Second, unknownActualAllowed)) &&
                   AreAnnotationsCompatible(expectedShape.ReturnType, actualShape.ReturnType, unknownActualAllowed);
        }

        return string.Equals(TypeTextSplitter.RemoveWhitespace(expectedText),
            TypeTextSplitter.RemoveWhitespace(actualText), StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return string.Empty;
        var text = TypeAliasRuntime.ExpandAnnotation(annotation).Trim();
        if (text.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            text = text[6..].Trim();
        return StripWrappingParentheses(text);
    }

    internal static bool TryParseShape(string? annotation, out Shape shape)
    {
        shape = default;
        if (string.IsNullOrWhiteSpace(annotation))
            return false;
        var text = TypeAliasRuntime.ExpandSignature(annotation);
        if (IsWholeNullableAnnotation(text)) text = text[..^1].Trim();
        var isAsync = false;
        if (text.StartsWith("async ", StringComparison.OrdinalIgnoreCase))
        {
            isAsync = true;
            text = text[6..].Trim();
        }

        text = StripWrappingParentheses(text);
        if (text.StartsWith("function<", StringComparison.OrdinalIgnoreCase) &&
            FunctionTypeDescription.TryParseInvocationSignature(text, out var fnParams, out var fnReturn))
        {
            shape = new Shape(fnParams, fnReturn, isAsync, true, fnReturn.Length > 0);
            return true;
        }

        if (!text.StartsWith('('))
            return false;
        var close = FindMatchingParenthesis(text, 0);
        if (close < 0)
            return false;
        var rest = text[(close + 1)..].TrimStart();
        if (!rest.StartsWith("->", StringComparison.Ordinal))
            return false;
        var returnType = rest[2..].Trim();
        if (returnType.Length == 0)
            return false;
        var inner = text[1..close].Trim();
        var parameters = inner.Length == 0
            ? []
            : TypeTextSplitter.SplitTopLevel(inner, ',').Select(static part => part.Trim()).ToList();
        shape = new Shape(parameters, returnType, isAsync, true, true);
        return true;
    }

    /// <summary>去掉包裹整个类型的分组括号，如 <c>((int) -> int)</c>。</summary>
    internal static string StripWrappingParentheses(string text)
    {
        while (text.Length >= 2 && text[0] == '(')
        {
            var close = FindMatchingParenthesis(text, 0);
            if (close != text.Length - 1)
                break;
            text = text[1..close].Trim();
        }

        return text;
    }

    private static int FindMatchingParenthesis(string text, int start)
    {
        var depth = 0;
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] == '(') depth++;
            else if (text[i] == ')')
            {
                depth--;
                if (depth == 0) return i;
            }
        }

        return -1;
    }

    public static string ReturnTypeOf(string? annotation) =>
        TryParseShape(annotation, out var shape) ? shape.ReturnType : string.Empty;

    public static IReadOnlyList<string> ParametersOf(string? annotation) =>
        TryParseShape(annotation, out var shape) ? shape.Parameters : [];
}
