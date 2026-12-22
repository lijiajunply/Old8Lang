using System.Collections;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Runtime;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译后端 union 构造校验、值相等、哈希与打印原语。
/// 只处理已求值的原生参数与生成的 union 实例，不执行 AST。
/// </summary>
public static class IlUnionIntrinsics
{
    public static string[] ResolveTypeArguments(
        IlClassInstance? instance,
        string[] requested,
        string[] genericParameters)
    {
        if (instance is null || requested.Length == 0 || genericParameters.Length == 0)
        {
            return requested;
        }

        var sourceParameters = instance.UnionGenericParameters;
        if (sourceParameters.Length == 0) sourceParameters = genericParameters;
        var actualArguments = instance.UnionTypeArguments;
        if (actualArguments.Length == 0) return requested;
        var result = new string[requested.Length];
        for (var index = 0; index < requested.Length; index++)
        {
            var parameterIndex = Array.IndexOf(sourceParameters, requested[index]);
            result[index] = parameterIndex >= 0 && parameterIndex < actualArguments.Length
                ? actualArguments[parameterIndex]
                : requested[index];
        }

        return result;
    }

    public static object? InvokeFactory(
        string className,
        string tagName,
        string[] fieldNames,
        string[] fieldTypes,
        string[] genericParameters,
        string[] typeArguments,
        IlCallArguments call,
        Func<IlCallArguments, object?> factory,
        SourcePosition position)
    {
        var mapping = BuildMapping(genericParameters, typeArguments);
        var count = fieldNames.Length;
        if (call.Positional.Length > count)
        {
            throw new TypeError(position, $"{count} 个参数", $"{call.Positional.Length} 个参数",
                $"union 标签 '{className}.{tagName}' 的负载数量不匹配");
        }

        for (var index = 0; index < count; index++)
        {
            var value = ResolveArgument(call, index, fieldNames[index], out var present);
            if (!present)
            {
                throw new ArgumentError(position, $"union 标签 '{className}.{tagName}' 缺少负载字段 '{fieldNames[index]}'");
            }

            ValidateField(className, tagName, fieldNames[index], fieldTypes[index], value, mapping, position);
        }

        foreach (var named in call.Named)
        {
            if (!fieldNames.Contains(named.Key, StringComparer.Ordinal))
            {
                throw new ArgumentError(position, $"union 标签 '{className}.{tagName}' 没有名为 '{named.Key}' 的负载字段");
            }
        }

        var result = factory(call);
        ApplyTypeArguments(result, typeArguments);
        return result;
    }

    public static object? InvokeConstructor(
        string className,
        string[][] tagSpecs,
        string[] genericParameters,
        string[] typeArguments,
        IlCallArguments call,
        Func<IlCallArguments, object?> factory,
        SourcePosition position)
    {
        if (call.Positional.Length == 0)
        {
            throw new TypeError(position, "string", "null", $"union '{className}' 构造缺少标签名");
        }

        var tagName = call.Positional[0] as string
                      ?? (call.Positional[0] is StringLangValue text ? text.Value : null);
        if (tagName is null)
        {
            throw new TypeError(position, "string", IlTypeIntrinsics.DescribeType(call.Positional[0]),
                $"union '{className}' 构造的标签名必须是字符串");
        }

        var spec = tagSpecs.FirstOrDefault(candidate => candidate.Length > 0 && candidate[0] == tagName);
        if (spec is null)
        {
            throw new TypeError(position, $"union '{className}' 不存在标签 '{tagName}'（未知标签）");
        }

        var maxArity = tagSpecs.Length == 0 ? 0 : tagSpecs.Max(candidate => (candidate.Length - 1) / 2);
        if (call.Positional.Length - 1 != maxArity)
        {
            throw new TypeError(position,
                $"union 标签 '{className}.{tagName}' 的构造参数数量不匹配：内部构造需要 {maxArity} 个负载槽位");
        }

        var mapping = BuildMapping(genericParameters, typeArguments);
        var fieldCount = (spec.Length - 1) / 2;
        for (var index = 0; index < maxArity; index++)
        {
            var rawValue = call.Positional[index + 1];
            if (index < fieldCount)
            {
                var fieldName = spec[1 + index * 2];
                var fieldType = spec[2 + index * 2];
                ValidateField(className, tagName, fieldName, fieldType, rawValue, mapping, position);
            }
            else if (!IsNullValue(rawValue))
            {
                throw new TypeError(position, "null", IlTypeIntrinsics.DescribeType(rawValue),
                    $"union 标签 '{className}.{tagName}' 不接受额外负载");
            }
        }

        var result = factory(call);
        ApplyTypeArguments(result, typeArguments);
        return result;
    }

    public static bool UnionEquals(IlClassInstance left, IlClassInstance right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (!left.IsUnionInstance || !right.IsUnionInstance) return false;
        if (!string.Equals(left.ClassName, right.ClassName, StringComparison.Ordinal)) return false;
        if (!string.Equals(left.UnionDeclarationIdentity, right.UnionDeclarationIdentity, StringComparison.Ordinal))
            return false;
        if (!TypeArgumentsEqual(left.UnionTypeArguments, right.UnionTypeArguments)) return false;
        if (!string.Equals(left.UnionTagName, right.UnionTagName, StringComparison.Ordinal)) return false;
        var leftPayload = left.UnionPayload ?? [];
        var rightPayload = right.UnionPayload ?? [];
        if (leftPayload.Count != rightPayload.Count) return false;
        for (var index = 0; index < leftPayload.Count; index++)
        {
            if (!IlRecordIntrinsics.FieldEquals(leftPayload[index], rightPayload[index])) return false;
        }

        return true;
    }

    public static int UnionHash(IlClassInstance instance)
    {
        var hash = new HashCode();
        hash.Add(instance.UnionTypeName ?? instance.ClassName);
        hash.Add(instance.UnionTagName ?? string.Empty);
        foreach (var argument in instance.UnionTypeArguments)
        {
            hash.Add(UnionRuntime.NormalizeTypeArgumentName(argument));
        }

        foreach (var payload in instance.UnionPayload ?? [])
        {
            hash.Add(FieldHash(payload));
        }

        return hash.ToHashCode();
    }

    public static string UnionToString(IlClassInstance instance)
    {
        var typeName = instance.UnionTypeName ?? instance.ClassName;
        var tagName = instance.UnionTagName ?? string.Empty;
        var tags = instance.UnionTags ?? [];
        var tag = tags.FirstOrDefault(candidate => string.Equals(candidate.Name, tagName, StringComparison.Ordinal));
        var fieldCount = tag.Name is null ? 0 : tag.Fields.Count;
        if (fieldCount == 0)
        {
            return $"{typeName}.{tagName}";
        }

        var payload = instance.UnionPayload ?? [];
        var parts = new List<string>(fieldCount);
        for (var index = 0; index < fieldCount && index < payload.Count; index++)
        {
            parts.Add(VMValueFormatter.FormatValueForDisplay(payload[index]));
        }

        return $"{typeName}.{tagName}({string.Join(", ", parts)})";
    }

    public static bool TypeArgumentsEqual(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if (left.Count != right.Count) return false;
        for (var index = 0; index < left.Count; index++)
        {
            if (!string.Equals(UnionRuntime.NormalizeTypeArgumentName(left[index]),
                    UnionRuntime.NormalizeTypeArgumentName(right[index]), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static void ValidateField(string className, string tagName, string fieldName, string fieldType,
        object? value, Dictionary<string, string>? mapping, SourcePosition position)
    {
        if (mapping is null && IsGenericParameter(fieldType))
        {
            return;
        }

        var expected = UnionRuntime.ResolveTypeParameters(fieldType, mapping);
        if (IsGenericParameter(expected))
        {
            return;
        }

        if (!IlTypeIntrinsics.Matches(value, expected))
        {
            throw new TypeError(position, expected, IlTypeIntrinsics.DescribeType(value),
                $"union 标签 '{className}.{tagName}' 的负载字段 '{fieldName}' 类型不匹配");
        }
    }

    private static bool IsGenericParameter(string typeText)
    {
        var trimmed = typeText.Trim();
        return trimmed.Length == 1 && char.IsUpper(trimmed[0]);
    }

    private static Dictionary<string, string>? BuildMapping(string[] genericParameters, string[] typeArguments)
    {
        if (genericParameters.Length == 0 || typeArguments.Length != genericParameters.Length) return null;
        var mapping = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < genericParameters.Length; index++)
        {
            mapping[genericParameters[index]] = UnionRuntime.NormalizeTypeArgumentName(typeArguments[index]);
        }

        return mapping;
    }

    private static object? ResolveArgument(IlCallArguments call, int index, string fieldName, out bool present)
    {
        if (call.Positional.Length > index)
        {
            present = true;
            return call.Positional[index];
        }

        foreach (var named in call.Named)
        {
            if (named.Key == fieldName)
            {
                present = true;
                return named.Value;
            }
        }

        present = false;
        return null;
    }

    private static void ApplyTypeArguments(object? result, string[] typeArguments)
    {
        if (result is IlClassInstance { IsUnionInstance: true } instance)
        {
            instance.SetUnionTypeArguments(typeArguments);
        }
    }

    private static int FieldHash(object? value)
    {
        if (value is null or NullLangValue) return 0;
        if (value is IlClassInstance { IsRecordInstance: true } or IlClassInstance { IsUnionInstance: true })
            return value.GetHashCode();
        if (value is LangValueType langValue)
        {
            return langValue switch
            {
                IntLangValue i => i.Value.GetHashCode(),
                DoubleLangValue d => d.Value.GetHashCode(),
                StringLangValue s => s.Value.GetHashCode(StringComparison.Ordinal),
                BoolLangValue b => b.Value.GetHashCode(),
                CharLangValue c => c.Value.GetHashCode(),
                _ => RuntimeHelpers.GetHashCode(langValue)
            };
        }

        if (value is IList or IDictionary or Array) return RuntimeHelpers.GetHashCode(value);
        return value.GetHashCode();
    }

    private static bool IsNullValue(object? value) => value is null or NullLangValue;
}
