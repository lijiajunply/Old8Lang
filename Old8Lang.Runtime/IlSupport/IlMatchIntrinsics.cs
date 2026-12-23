using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Execution;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译后端 match 表达式的运行期原语：只负责取值、类型/范围/结构判定与解包，
/// 不持有 AST、不调用解释器。模式分支本身由生成的 C# 代码按顺序求值。
/// </summary>
public static class IlMatchIntrinsics
{
    public static object? NoMatch(SourcePosition position) =>
        throw new InvalidOperationError(position, "Match 表达式没有匹配的分支");

    public static bool GuardTrue(object? value) =>
        value is true or BoolLangValue { Value: true };

    public static bool MatchRange(object? value, object? start, object? end, bool includeStart, bool includeEnd)
    {
        if (!TryGetNumeric(value, out var numValue) ||
            !TryGetNumeric(start, out var startNum) ||
            !TryGetNumeric(end, out var endNum))
        {
            return false;
        }

        var inRange = includeStart ? numValue >= startNum : numValue > startNum;
        return inRange && (includeEnd ? numValue <= endNum : numValue < endNum);
    }

    private static bool TryGetNumeric(object? value, out double result)
    {
        switch (UnwrapValue(value))
        {
            case int intValue:
                result = intValue;
                return true;
            case long longValue:
                result = longValue;
                return true;
            case short shortValue:
                result = shortValue;
                return true;
            case byte byteValue:
                result = byteValue;
                return true;
            case sbyte sbyteValue:
                result = sbyteValue;
                return true;
            case double doubleValue:
                result = doubleValue;
                return true;
            case float floatValue:
                result = floatValue;
                return true;
            case decimal decimalValue:
                result = (double)decimalValue;
                return true;
            case char charValue:
                result = charValue;
                return true;
            default:
                result = 0;
                return false;
        }
    }

    public static bool MatchType(object? value, string typeAnnotation)
    {
        if (TypeSystem.TypeAliasRuntime.MatchInstance(typeAnnotation, value,
                baseType => MatchType(value, baseType)) is { } aliasMatch)
            return aliasMatch;

        var raw = UnwrapValue(value);
        if (raw is NativeAnyLangValue native)
        {
            raw = native.GetNativeObject() ?? raw;
        }

        return typeAnnotation.ToLowerInvariant() switch
        {
            "int" => raw is int or long or short or byte or sbyte or IntLangValue,
            "double" => raw is double or float or decimal or DoubleLangValue,
            "string" => raw is string or StringLangValue,
            "bool" => raw is bool or BoolLangValue,
            "char" => raw is char or CharLangValue,
            "list" => raw is ListLangValue or List<object?> or (IList and not Array),
            "dict" => raw is DictionaryLangValue or IDictionary,
            "tuple" => raw is TupleLangValue or ITuple || VmTupleShape.TryGetElements(raw, out _),
            "array" => raw is ArrayLangValue or Array,
            _ => false
        };
    }

    public static bool LiteralEquals(object? expected, object? actual)
    {
        if (expected is null)
        {
            return actual is null or NullLangValue;
        }

        if (actual is NullLangValue)
        {
            return false;
        }

        var expectedValue = UnwrapScalar(expected);
        var actualValue = UnwrapScalar(actual);
        if (expectedValue is null)
        {
            return actualValue is null;
        }

        if (expectedValue is long longExpected)
        {
            return actualValue switch
            {
                long actualLong => actualLong == longExpected,
                int actualInt => actualInt == longExpected,
                double actualDouble => actualDouble == longExpected,
                _ => false
            };
        }

        if (expectedValue is double doubleExpected)
        {
            return actualValue switch
            {
                double actualDouble => actualDouble == doubleExpected,
                long actualLong => actualLong == doubleExpected,
                int actualInt => actualInt == doubleExpected,
                _ => false
            };
        }

        return expectedValue.Equals(actualValue);
    }

    private static object? UnwrapScalar(object? value)
    {
        return UnwrapValue(value) switch
        {
            null or NullLangValue => null,
            IntLangValue intValue => intValue.Value,
            DoubleLangValue doubleValue => doubleValue.Value,
            StringLangValue stringValue => stringValue.Value,
            BoolLangValue boolValue => boolValue.Value,
            CharLangValue charValue => charValue.Value,
            var other => other
        };
    }

    public static object?[]? GetTupleItems(object? value)
    {
        if (value is not TupleLangValue tuple)
        {
            return null;
        }

        var result = new object?[tuple.ItemValues.Count];
        for (var index = 0; index < result.Length; index++)
        {
            result[index] = UnwrapValue(tuple.ItemValues[index]);
        }

        return result;
    }

    public static object?[]? GetListItems(object? value)
    {
        switch (value)
        {
            case ListLangValue listValue:
                return [.. listValue.Values.Select(UnwrapValue)];

            case ArrayLangValue arrayValue:
                return [.. arrayValue.RunResult.Select(UnwrapValue)];

            case object?[] array:
                return [.. array.Select(UnwrapValue)];

            case List<object?> list:
                return [.. list.Select(UnwrapValue)];

            case string:
                return null;

            case IList rawList:
            {
                var result = new object?[rawList.Count];
                for (var index = 0; index < rawList.Count; index++)
                {
                    result[index] = UnwrapValue(rawList[index]);
                }

                return result;
            }

            default:
                return null;
        }
    }

    public static List<object?> RestTail(object?[] items, int fixedCount)
    {
        var tail = new List<object?>(Math.Max(0, items.Length - fixedCount));
        for (var index = fixedCount; index < items.Length; index++)
        {
            tail.Add(items[index]);
        }

        return tail;
    }

    public static bool IsObjectLike(object? value) =>
        value is IlClassInstance or DictionaryLangValue or AnyLangValue or BytecodeObjectInstance
            or NativeAnyLangValue or LangObject or IDictionary;

    public static bool TryGetMember(object? target, string memberName, out object? value)
    {
        switch (target)
        {
            case IlClassInstance instance:
                if (instance.TryGetField(memberName, out var fieldValue))
                {
                    value = UnwrapValue(fieldValue);
                    return true;
                }

                value = null;
                return false;

            case DictionaryLangValue dictionary:
                foreach (var (key, item) in dictionary.Value)
                {
                    if (key is StringLangValue { Value: var keyText } && keyText == memberName)
                    {
                        value = UnwrapValue(item);
                        return true;
                    }
                }

                value = null;
                return false;

            case AnyLangValue any:
                if (any.InstanceData.TryGetValue(memberName, out var instanceValue))
                {
                    value = UnwrapValue(instanceValue);
                    return true;
                }

                value = null;
                return false;

            case BytecodeObjectInstance vmObject:
                if (vmObject.TryGetFieldVmValue(memberName, out var vmValue))
                {
                    value = UnwrapValue(vmValue.ToObject());
                    return true;
                }

                value = null;
                return false;

            case NativeAnyLangValue nativeAny:
                if (nativeAny.GetNativeObject() is { } nativeTarget)
                {
                    return TryGetMember(nativeTarget, memberName, out value);
                }

                value = null;
                return false;

            case LangObject:
                var field = target.GetType().GetField(
                    memberName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                    BindingFlags.FlattenHierarchy);
                if (field is not null && field.IsPublic)
                {
                    value = UnwrapValue(field.GetValue(target));
                    return true;
                }

                value = null;
                return false;

            case IDictionary rawDictionary:
                foreach (DictionaryEntry entry in rawDictionary)
                {
                    if ((entry.Key is string keyText && keyText == memberName) ||
                        (entry.Key is StringLangValue langKey && langKey.Value == memberName))
                    {
                        value = UnwrapValue(entry.Value);
                        return true;
                    }
                }

                value = null;
                return false;

            default:
                value = null;
                return false;
        }
    }

    public static bool MatchesUnion(object? value, string typeName, string tagName,
        string[] typeArguments, int expectedPayloadCount, string? declarationIdentity = null)
    {
        if (!UnionRuntime.TryGetUnionParts(value, out var className, out var actualTag,
                out var tags, out var payload, out var actualIdentity, out var actualTypeArguments))
        {
            return false;
        }

        if (declarationIdentity is not null &&
            !string.Equals(declarationIdentity, actualIdentity?.ToString(), StringComparison.Ordinal))
        {
            return false;
        }

        if (!UnionRuntime.MatchesTypeName(typeName, className) ||
            !UnionRuntime.TypeArgumentsMatch(typeArguments, actualTypeArguments) ||
            !string.Equals(tagName, actualTag, StringComparison.Ordinal))
        {
            return false;
        }

        var tag = tags.FirstOrDefault(tag => string.Equals(tag.Name, tagName, StringComparison.Ordinal));
        return tag is not null && tag.Fields.Count == expectedPayloadCount &&
               payload.Count >= expectedPayloadCount;
    }

    public static object?[]? TryGetUnionPayload(object? value, string typeName, string tagName,
        string[] typeArguments, int expectedPayloadCount, string? declarationIdentity = null)
    {
        if (!MatchesUnion(value, typeName, tagName, typeArguments, expectedPayloadCount, declarationIdentity))
        {
            return null;
        }

        UnionRuntime.TryGetUnionParts(value, out _, out _, out _, out var payload, out _, out _);
        var result = new object?[expectedPayloadCount];
        for (var index = 0; index < expectedPayloadCount; index++)
        {
            result[index] = UnwrapValue(payload[index]);
        }

        return result;
    }

    private static object? UnwrapValue(object? value) => value switch
    {
        null or NullLangValue => null,
        BoolLangValue boolValue => boolValue.Value,
        IntLangValue intValue => intValue.Value,
        DoubleLangValue doubleValue => doubleValue.Value,
        StringLangValue stringValue => stringValue.Value,
        CharLangValue charValue => charValue.Value,
        _ => value
    };
}
