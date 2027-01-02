using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.TypeSystem;

namespace Old8Lang.Execution;

/// <summary>Result 传播 <c>&lt;-?</c> 的共享校验与类型拆分规则。</summary>
public static class ResultPropagationRuntime
{
    public readonly record struct PropagationSplit(bool IsOk, object? Payload);

    /// <summary>判断返回注解展开后是否为内置 <c>Result&lt;T, E&gt;</c>（别名同样展开）。</summary>
    public static bool IsResultReturnAnnotation(string? returnType)
    {
        if (string.IsNullOrWhiteSpace(returnType)) return false;
        var text = TypeAliasRuntime.ExpandAnnotation(returnType).Trim();
        return text.StartsWith("Result<", StringComparison.Ordinal) && text.EndsWith('>');
    }

    /// <summary>解析目标返回类型 <c>Result&lt;T, E&gt;</c> 的顶层实参。</summary>
    public static IReadOnlyList<string> ParseTargetTypeArguments(string? returnType, SourcePosition position,
        bool targetIsBuiltinResult = true)
    {
        if (string.IsNullOrWhiteSpace(returnType))
            throw new TypeError(position, "Result<T, E>", "无返回类型注解",
                "Result 传播只能用于显式 Returns(Result<T, E>) 的同步函数");

        var text = TypeAliasRuntime.ExpandAnnotation(returnType).Trim();
        if (!text.StartsWith("Result<", StringComparison.Ordinal) || !text.EndsWith('>'))
            throw new TypeError(position, "Result<T, E>", text,
                "Result 传播只能用于返回内置 Result<T, E> 的函数");
        if (!targetIsBuiltinResult)
            throw new TypeError(position, "内置 Result<T, E>", text,
                "Result 传播的目标 Result 被用户声明遮蔽，不是内置 Result");

        var inner = text["Result<".Length..^1];
        var args = new List<string>();
        var depth = 0;
        var start = 0;
        for (var index = 0; index < inner.Length; index++)
        {
            var ch = inner[index];
            if (ch is '(' or '[' or '<') depth++;
            else if (ch is ')' or ']' or '>')
            {
                depth--;
                if (depth < 0)
                    throw new TypeError(position, "Result<T, E>", text,
                        "Result 传播的目标类型实参括号不匹配");
            }
            else if (ch == ',' && depth == 0)
            {
                args.Add(inner[start..index].Trim());
                start = index + 1;
            }
        }
        args.Add(inner[start..].Trim());
        if (depth != 0 || args.Count != 2 || args.Any(string.IsNullOrWhiteSpace))
            throw new TypeError(position, "Result<T, E>", text,
                "Result 传播需要两个类型实参");
        return args;
    }

    /// <summary>解释器入口：校验并返回原值，供后续 switch 解包。</summary>
    public static LangValueType ValidateValue(LangValueType value, string targetReturnType, SourcePosition position)
    {
        ValidateCore(value, targetReturnType, position);
        return value;
    }

    /// <summary>IL/VM 入口：接受原始对象并返回原对象。</summary>
    public static object? ValidateObject(object? value, string targetReturnType, SourcePosition position,
        Func<object?, string, bool>? payloadMatches = null)
    {
        if (value is LangValueType langValue)
        {
            ValidateCore(langValue, targetReturnType, position);
            return value;
        }

        var targetArgs = ParseTargetTypeArguments(targetReturnType, position);
        if (!UnionRuntime.TryGetUnionParts(value, out var className, out var tagName, out _,
                out var rawPayload, out var identity, out var typeArguments) ||
            !string.Equals(className, "Result", StringComparison.Ordinal) ||
            !(UnionRuntime.GetExternalDeclarationIdentity(identity) ?? identity?.ToString() ?? "")
                .Contains("<ResultPrelude>", StringComparison.Ordinal))
        {
            throw new TypeError(position, "内置 Result<T, E>", value?.GetType().Name ?? "null",
                "Result 传播操作数必须是内置 Result 值");
        }

        if (tagName is not ("Ok" or "Err") || typeArguments.Count < 2)
            throw new TypeError(position, "Result<T, E>", className,
                "Result 传播操作数必须是带完整类型实参的 Result");
        var sourceErrorType = UnionRuntime.NormalizeExternalTypeArgument(typeArguments[1]);
        var targetErrorType = UnionRuntime.NormalizeExternalTypeArgument(targetArgs[1]);
        if (!AreErrorTypesCompatible(sourceErrorType, targetErrorType))
        {
            throw new TypeError(position, $"Result<T, {targetErrorType}>", $"Result<T, {sourceErrorType}>",
                "Result 传播要求源与目标 Result 的错误类型相同（动态边界 any/object 除外）");
        }

        if (tagName == "Err" && rawPayload.Count > 0)
            ValidateErrorConstraint(targetReturnType, rawPayload[0], position);
        if (tagName == "Err" && !IsDynamicBoundary(targetErrorType) &&
            rawPayload.Count > 0 &&
            !(payloadMatches ?? Old8Lang.Runtime.IlSupport.IlTypeIntrinsics.Matches)(rawPayload[0], targetArgs[1]))
        {
            throw new TypeError(position, targetArgs[1], "Err 载荷",
                "Result 传播的 Err 载荷与目标错误类型不兼容");
        }
        return value;
    }

    private static void ValidateCore(LangValueType value, string targetReturnType, SourcePosition position)
    {
        var targetArgs = ParseTargetTypeArguments(targetReturnType, position);
        if (!TryGetTypeArguments(value, out var isOk, out var payloadValue, out var sourceTypeArguments))
        {
            throw new TypeError(position, "内置 Result<T, E>", value.TypeToString(),
                "Result 传播操作数必须是内置 Result 值");
        }

        if (sourceTypeArguments.Count < 2)
            throw new TypeError(position, "Result<T, E>", value.TypeToString(),
                "Result 传播操作数缺少 Result 类型实参");

        var sourceErrorType = UnionRuntime.NormalizeExternalTypeArgument(sourceTypeArguments[1]);
        var targetErrorType = UnionRuntime.NormalizeExternalTypeArgument(targetArgs[1]);
        if (!AreErrorTypesCompatible(sourceErrorType, targetErrorType))
        {
            throw new TypeError(position, $"Result<T, {targetErrorType}>", $"Result<T, {sourceErrorType}>",
                "Result 传播要求源与目标 Result 的错误类型相同（动态边界 any/object 除外）");
        }

        if (!isOk) ValidateErrorConstraint(targetReturnType, payloadValue, position);
        if (!isOk && !IsDynamicBoundary(targetErrorType) && payloadValue is not null &&
            !Old8Lang.Runtime.IlSupport.IlTypeIntrinsics.Matches(payloadValue, targetArgs[1]))
        {
            throw new TypeError(position, targetArgs[1], payloadValue!.TypeToString(),
                "Result 传播的 Err 载荷与目标错误类型不兼容");
        }
    }

    private static void ValidateErrorConstraint(string returnType, object? payload, SourcePosition position)
    {
        var text = returnType.Trim();
        // 仅解开最外层别名，保留错误参数上的精化谓词。
        while (!text.StartsWith("Result<", StringComparison.Ordinal))
        {
            var open = text.IndexOf('<');
            var alias = TypeAliasRuntime.Find(open < 0 ? text : text[..open]);
            if (alias is null || alias.IsDistinct) return;
            var arguments = open < 0 ? [] : TypeTextSplitter.SplitTopLevel(text[(open + 1)..^1], ',');
            if (alias.TypeParameters.Count != arguments.Count) return;
            var mapping = alias.TypeParameters.Zip(arguments).ToDictionary(pair => pair.First, pair => pair.Second);
            text = TypeAliasRuntime.ReplaceTypeParameters(alias.TargetType, mapping).Trim();
        }
        var args = TypeTextSplitter.SplitTopLevel(text["Result<".Length..^1], ',');
        if (args.Count == 2 && TypeAliasRuntime.MayRequireValidation(args[1]))
            TypeAliasRuntime.ValidateValueAt(args[1], InstanceMethods.Core.IlValueBridge.Wrap(payload), position, "Result.Err");
    }

    private static bool AreErrorTypesCompatible(string sourceErrorType, string targetErrorType) =>
        string.Equals(TypeTextSplitter.RemoveWhitespace(sourceErrorType),
            TypeTextSplitter.RemoveWhitespace(targetErrorType), StringComparison.OrdinalIgnoreCase) ||
        IsDynamicBoundary(sourceErrorType) || IsDynamicBoundary(targetErrorType);

    private static bool IsDynamicBoundary(string typeArgument) =>
        typeArgument.Equals("any", StringComparison.OrdinalIgnoreCase) ||
        typeArgument.Equals("object", StringComparison.OrdinalIgnoreCase) ||
        typeArgument.Equals("dynamic", StringComparison.OrdinalIgnoreCase);

    /// <summary>解释运行期拆出 Ok/Err 标签；非内置 Result 报类型错误。</summary>
    public static PropagationSplit Split(LangValueType value, SourcePosition position)
    {
        if (!TryGetTypeArguments(value, out var isOk, out var payload, out _))
        {
            throw new TypeError(position, "内置 Result<T, E>", value.TypeToString(),
                "Result 传播操作数必须是内置 Result 值");
        }
        return new PropagationSplit(isOk, payload);
    }

    /// <summary>拆分原始对象（IL/VM 使用）。</summary>
    public static PropagationSplit SplitObject(object? value, SourcePosition position) =>
        Split(StructuralPatternRuntime.ToLangValue(value), position);

    private static bool TryGetTypeArguments(LangValueType value, out bool isOk, out LangValueType? payloadValue,
        out IReadOnlyList<string> typeArguments)
    {
        isOk = false;
        payloadValue = null;
        typeArguments = [];
        if (!UnionRuntime.TryGetUnionParts(value, out var className, out var tagName, out _,
                out var payload, out var identity, out typeArguments))
            return false;
        if (!string.Equals(className, "Result", StringComparison.Ordinal))
            return false;
        var identityText = UnionRuntime.GetExternalDeclarationIdentity(identity) ?? identity?.ToString() ?? "";
        if (!identityText.Contains("<ResultPrelude>", StringComparison.Ordinal))
            return false;
        if (tagName == "Ok") isOk = true;
        else if (tagName != "Err") return false;
        payloadValue = payload.Count > 0
            ? StructuralPatternRuntime.ToLangValue(payload[0])
            : NullLangValue.Instance;
        return true;
    }
}
