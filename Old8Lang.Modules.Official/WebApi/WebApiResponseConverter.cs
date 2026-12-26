using System.Collections;
using System.Globalization;
using System.Text.Json;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.NetLib;

namespace Old8Lang.Modules.Official;

/// <summary>
/// 把路由处理器的返回值转换为 HTTP 响应
/// </summary>
internal static class WebApiResponseConverter
{
    private const int MaxSerializationDepth = 32;

    public static WebApiResponseSnapshot Convert(object? value)
    {
        // 解释器会把宿主对象包装成 NativeAnyLangValue，先取出其中的响应对象。
        if (value is NativeAnyLangValue wrapped)
        {
            value = wrapped.GetNativeObject();
        }

        return value is WebApiResponse response ? response.Snapshot : ConvertBody(value);
    }

    /// <summary>回调没有返回值，或返回 null</summary>
    public static bool IsEmpty(object? value) => value is null or NullLangValue or VoidLangValue;

    public static WebApiResponseSnapshot ConvertBody(object? value)
    {
        if (IsEmpty(value))
        {
            return WebApiResponseSnapshot.NoContent();
        }

        if (value is string nativeString)
        {
            return WebApiResponseSnapshot.PlainText(nativeString);
        }

        if (value is StringLangValue strVal)
        {
            return WebApiResponseSnapshot.PlainText(strVal.Value);
        }

        var visiting = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var clrObj = ConvertValueToJsonObject(value, 0, visiting);
        var json = JsonSerializer.Serialize(clrObj);
        return WebApiResponseSnapshot.Json(json);
    }

    private static object? ConvertValueToJsonObject(
        object? value,
        int depth,
        HashSet<object> visiting)
    {
        if (depth > MaxSerializationDepth)
        {
            throw new InvalidOperationException("响应对象嵌套深度超过上限。");
        }

        switch (value)
        {
            case null:
            case NullLangValue:
            case VoidLangValue:
                return null;
            case StringLangValue s:
                return s.Value;
            case string s:
                return s;
            case IntLangValue i:
                return i.Value;
            case int i:
                return i;
            case long l:
                return l;
            case short sh:
                return sh;
            case byte b:
                return b;
            case sbyte sb:
                return sb;
            case uint ui:
                return ui;
            case ulong ul:
                return ul;
            case ushort us:
                return us;
            case DoubleLangValue d:
                if (!double.IsFinite(d.Value))
                {
                    throw new InvalidOperationException("无法将 NaN 或 Infinity 序列化为 JSON。");
                }
                return d.Value;
            case double d:
                if (!double.IsFinite(d))
                {
                    throw new InvalidOperationException("无法将 NaN 或 Infinity 序列化为 JSON。");
                }
                return d;
            case float f:
                if (!float.IsFinite(f))
                {
                    throw new InvalidOperationException("无法将 NaN 或 Infinity 序列化为 JSON。");
                }
                return f;
            case decimal m:
                return m;
            case BoolLangValue bv:
                return bv.Value;
            case bool b:
                return b;
            case CharLangValue c:
                return c.Value.ToString();
            case char c:
                return c.ToString();

            case DictionaryLangValue dict:
                ThrowIfContainerDepthExceeded(depth);
                if (!visiting.Add(dict))
                {
                    throw new InvalidOperationException("检测到循环引用，无法序列化为 JSON。");
                }
                try
                {
                    var map = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var (k, v) in dict.Value)
                    {
                        var keyStr = k switch
                        {
                            StringLangValue ks => ks.Value,
                            _ => k.ToDisplayString()
                        };
                        map[keyStr] = ConvertValueToJsonObject(v, depth + 1, visiting);
                    }
                    return map;
                }
                finally
                {
                    visiting.Remove(dict);
                }

            case ListLangValue list:
                ThrowIfContainerDepthExceeded(depth);
                if (!visiting.Add(list))
                {
                    throw new InvalidOperationException("检测到循环引用，无法序列化为 JSON。");
                }
                try
                {
                    var result = new List<object?>(list.Values.Count);
                    foreach (var item in list.Values)
                    {
                        result.Add(ConvertValueToJsonObject(item, depth + 1, visiting));
                    }
                    return result;
                }
                finally
                {
                    visiting.Remove(list);
                }

            case ArrayLangValue array:
                ThrowIfContainerDepthExceeded(depth);
                if (!visiting.Add(array))
                {
                    throw new InvalidOperationException("检测到循环引用，无法序列化为 JSON。");
                }
                try
                {
                    var result = new List<object?>(array.RunResult.Length);
                    foreach (var item in array.RunResult)
                    {
                        result.Add(ConvertValueToJsonObject(item, depth + 1, visiting));
                    }
                    return result;
                }
                finally
                {
                    visiting.Remove(array);
                }

            case IDictionary nativeDict:
                ThrowIfContainerDepthExceeded(depth);
                if (!visiting.Add(nativeDict))
                {
                    throw new InvalidOperationException("检测到循环引用，无法序列化为 JSON。");
                }
                try
                {
                    var map = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (DictionaryEntry entry in nativeDict)
                    {
                        var keyStr = ConvertKey(entry.Key);
                        map[keyStr] = ConvertValueToJsonObject(entry.Value, depth + 1, visiting);
                    }
                    return map;
                }
                finally
                {
                    visiting.Remove(nativeDict);
                }

            case IList nativeList:
                ThrowIfContainerDepthExceeded(depth);
                if (!visiting.Add(nativeList))
                {
                    throw new InvalidOperationException("检测到循环引用，无法序列化为 JSON。");
                }
                try
                {
                    var result = new List<object?>(nativeList.Count);
                    foreach (var item in nativeList)
                    {
                        result.Add(ConvertValueToJsonObject(item, depth + 1, visiting));
                    }
                    return result;
                }
                finally
                {
                    visiting.Remove(nativeList);
                }

            case LangValueType other:
                throw new InvalidOperationException($"不支持将类型 '{other.TypeToString()}' 序列化为 JSON 响应。");

            default:
                throw new InvalidOperationException(
                    $"不支持将类型 '{value.GetType().Name}' 序列化为 JSON 响应。");
        }
    }

    private static void ThrowIfContainerDepthExceeded(int depth)
    {
        if (depth >= MaxSerializationDepth)
        {
            throw new InvalidOperationException("响应对象嵌套深度超过上限。");
        }
    }

    private static string ConvertKey(object? key)
    {
        return key switch
        {
            null => "null",
            string s => s,
            StringLangValue s => s.Value,
            CharLangValue c => c.Value.ToString(),
            char c => c.ToString(),
            LangValueType value => value.ToDisplayString(),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => key.ToString() ?? string.Empty
        };
    }
}
