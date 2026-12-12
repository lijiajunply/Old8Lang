using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Execution;

namespace Old8Lang.Debugging;

/// <summary>
/// 调试求值器共享的只读值访问逻辑（成员、下标、切片、类型判断与格式化）。
/// </summary>
/// <remarks>
/// 这里只处理与执行后端无关的 CLR 表示；各后端特有的对象形态（例如解释模式的
/// <c>AnyLangValue</c>）由对应 <see cref="IDebugVariableProvider"/> 先转换再委托过来。
/// 所有入口都是纯读取，不会触发用户代码。
/// </remarks>
public static class DebugValueAccess
{
    /// <summary>读取对象成员：对象字段、字典键、集合长度等。</summary>
    public static bool TryGetMember(object? target, string memberName, out object? value)
    {
        value = null;
        switch (target)
        {
            case null:
                return false;
            case BytecodeObjectInstance instance:
                return instance.Fields.TryGetValue(memberName, out value);
            case IDictionary<string, object?> dictionary:
                return dictionary.TryGetValue(memberName, out value);
            case IReadOnlyDictionary<string, object?> readOnlyDictionary:
                return readOnlyDictionary.TryGetValue(memberName, out value);
            case IDictionary dictionary:
                if (dictionary.Contains(memberName))
                {
                    value = dictionary[memberName];
                    return true;
                }

                return false;
            case string text when memberName is "Length" or "length":
                value = text.Length;
                return true;
            case Array array when memberName is "Length" or "Count":
                value = array.Length;
                return true;
            case ICollection collection when memberName == "Count":
                value = collection.Count;
                return true;
            case ITuple tuple when memberName == "Length":
                value = GetTupleItems(tuple).Length;
                return true;
            default:
                return false;
        }
    }

    /// <summary>按下标读取元素，支持负数索引（-1 表示最后一个元素）。</summary>
    public static bool TryGetIndex(object? target, object? index, out object? value)
    {
        value = null;
        if (target is null)
        {
            return false;
        }

        // 字典先按原始键查找，允许字符串键；非整型键不再参与下标路径。
        if (target is IDictionary dictionary)
        {
            if (index is not null && dictionary.Contains(index))
            {
                value = dictionary[index];
                return true;
            }

            return false;
        }

        if (!TryToInt(index, out var rawIndex))
        {
            return false;
        }

        switch (target)
        {
            case string text:
            {
                var position = NormalizeIndex(rawIndex, text.Length);
                if (position < 0 || position >= text.Length)
                {
                    return false;
                }

                value = text[position];
                return true;
            }
            case IList list:
            {
                var position = NormalizeIndex(rawIndex, list.Count);
                if (position < 0 || position >= list.Count)
                {
                    return false;
                }

                value = list[position];
                return true;
            }
            case ITuple tuple:
            {
                var items = GetTupleItems(tuple);
                var position = NormalizeIndex(rawIndex, items.Length);
                if (position < 0 || position >= items.Length)
                {
                    return false;
                }

                value = items[position];
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary>读取切片，端点缺省时使用自然边界，支持负数索引与负步长。</summary>
    public static bool TryGetSlice(object? target, object? start, object? end, object? step, [NotNullWhen(true)] out object? value)
    {
        value = null;

        int? startIndex = null;
        int? endIndex = null;
        var stepValue = 1;

        if (start is not null)
        {
            if (!TryToInt(start, out var parsedStart))
            {
                return false;
            }

            startIndex = parsedStart;
        }

        if (end is not null)
        {
            if (!TryToInt(end, out var parsedEnd))
            {
                return false;
            }

            endIndex = parsedEnd;
        }

        if (step is not null)
        {
            if (!TryToInt(step, out stepValue) || stepValue == 0)
            {
                return false;
            }
        }

        switch (target)
        {
            case string text:
            {
                var builder = new StringBuilder();
                foreach (var position in EnumerateSlice(text.Length, startIndex, endIndex, stepValue))
                {
                    builder.Append(text[position]);
                }

                value = builder.ToString();
                return true;
            }
            case IList list:
            {
                var result = new List<object?>();
                foreach (var position in EnumerateSlice(list.Count, startIndex, endIndex, stepValue))
                {
                    result.Add(list[position]);
                }

                value = result;
                return true;
            }
            case ITuple tuple:
            {
                var items = GetTupleItems(tuple);
                var result = new List<object?>();
                foreach (var position in EnumerateSlice(items.Length, startIndex, endIndex, stepValue))
                {
                    result.Add(items[position]);
                }

                value = result;
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary>判断集合是否包含指定元素（字符串按子串判断）。</summary>
    public static bool Contains(object? collection, object? item)
    {
        switch (collection)
        {
            case null:
                return false;
            case string text:
                return item is char c ? text.Contains(c) : text.Contains(Format(item), StringComparison.Ordinal);
            case IDictionary dictionary:
                return item is not null && dictionary.Contains(item);
            case IList list:
                foreach (var element in list)
                {
                    if (ValuesEqual(element, item))
                    {
                        return true;
                    }
                }

                return false;
            case ICollection collectionItems:
                foreach (var element in collectionItems)
                {
                    if (ValuesEqual(element, item))
                    {
                        return true;
                    }
                }

                return false;
            default:
                return false;
        }
    }

    /// <summary>获取集合/字符串长度。</summary>
    public static bool TryGetLength(object? value, out int length)
    {
        switch (value)
        {
            case null:
                length = 0;
                return false;
            case string text:
                length = text.Length;
                return true;
            case ICollection collection:
                length = collection.Count;
                return true;
            case ITuple tuple:
                length = GetTupleItems(tuple).Length;
                return true;
            default:
                length = 0;
                return false;
        }
    }

    /// <summary>取元组的语言层直接元素；VM 登记的扁平元素优先，未登记时按 <see cref="ITuple"/> 展开。</summary>
    private static object?[] GetTupleItems(ITuple tuple) =>
        TupleElementStore.TryGetElements(tuple, out var stored)
            ? stored
            : Enumerable.Range(0, tuple.Length).Select(i => tuple[i]).ToArray();

    /// <summary>按语言类型名判断值是否匹配（用于 <c>is</c> 表达式）。</summary>
    public static bool IsInstanceOf(object? value, string typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return false;
        }

        var normalized = StripTypeArguments(typeName.Trim());
        return normalized switch
        {
            "null" or "void" => value is null,
            "object" or "any" => true,
            "int" or "integer" or "long" or "short" or "byte" or "number" => IsIntegral(value),
            "double" or "float" or "decimal" => IsIntegral(value) || value is double or float or decimal,
            "bool" or "boolean" => value is bool,
            "string" or "str" => value is string,
            "char" => value is char,
            "list" or "array" => value is IList or Array,
            "dict" or "dictionary" or "map" => value is IDictionary or IReadOnlyDictionary<string, object?>,
            "tuple" => value is ITuple,
            _ => value is BytecodeObjectInstance instance &&
                 string.Equals(instance.ClassName, normalized, StringComparison.Ordinal)
        };
    }

    /// <summary>获取语言层面的类型名。</summary>
    public static string GetTypeName(object? value)
    {
        return value switch
        {
            null => "null",
            bool => "bool",
            string => "string",
            char => "char",
            double or float or decimal => "double",
            sbyte or byte or short or ushort or int or uint or long or ulong => "int",
            BytecodeObjectInstance instance => instance.ClassName,
            Array => "array",
            IDictionary => "dict",
            IList => "list",
            ITuple => "tuple",
            _ => value.GetType().Name
        };
    }

    /// <summary>把值格式化为调试显示文本（字符串不加引号，用于字符串插值）。</summary>
    public static string Format(object? value)
    {
        return value switch
        {
            null => "null",
            bool b => b ? "true" : "false",
            string s => s,
            char c => c.ToString(),
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            float f => f.ToString("R", CultureInfo.InvariantCulture),
            decimal m => m.ToString(CultureInfo.InvariantCulture),
            BytecodeObjectInstance instance =>
                $"{instance.ClassName} {{ {string.Join(", ", instance.Fields.Select(pair => $"{pair.Key}: {Format(pair.Value)}"))} }}",
            IDictionary dictionary =>
                $"{{ {string.Join(", ", dictionary.Keys.Cast<object?>().Select(key => $"{Format(key)}: {Format(dictionary[key!])}"))} }}",
            IList list => $"[{string.Join(", ", list.Cast<object?>().Select(Format))}]",
            _ => value.ToString() ?? "null"
        };
    }

    /// <summary>语言层面的相等比较（数值按数值比较，字符串按序数比较）。</summary>
    public static bool ValuesEqual(object? left, object? right)
    {
        if (left is null && right is null)
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        if (IsIntegral(left) && IsIntegral(right))
        {
            return TryToLong(left, out var leftLong) && TryToLong(right, out var rightLong) && leftLong == rightLong;
        }

        if (TryToDouble(left, out var leftNumber) && TryToDouble(right, out var rightNumber))
        {
            return Math.Abs(leftNumber - rightNumber) < 1e-12;
        }

        if (left is string leftText && right is string rightText)
        {
            return string.Equals(leftText, rightText, StringComparison.Ordinal);
        }

        return left.Equals(right);
    }

    /// <summary>判断是否为整数类型。</summary>
    public static bool IsIntegral(object? value) =>
        value is sbyte or byte or short or ushort or int or uint or long or ulong;

    /// <summary>尝试把值转换为 long。</summary>
    public static bool TryToLong(object? value, out long result)
    {
        switch (value)
        {
            case sbyte v: result = v; return true;
            case byte v: result = v; return true;
            case short v: result = v; return true;
            case ushort v: result = v; return true;
            case int v: result = v; return true;
            case uint v: result = v; return true;
            case long v: result = v; return true;
            case ulong v when v <= long.MaxValue: result = (long)v; return true;
            case char v: result = v; return true;
            case double v when Math.Abs(v - Math.Round(v)) < 1e-12 && v is >= long.MinValue and <= long.MaxValue:
                result = (long)v;
                return true;
            case float v when Math.Abs(v - Math.Round(v)) < 1e-6 && v is >= long.MinValue and <= long.MaxValue:
                result = (long)v;
                return true;
            case decimal v when v == decimal.Truncate(v) && v is >= long.MinValue and <= long.MaxValue:
                result = (long)v;
                return true;
            case bool v: result = v ? 1 : 0; return true;
            default: result = 0; return false;
        }
    }

    /// <summary>尝试把值转换为 int（超出范围时失败）。</summary>
    public static bool TryToInt(object? value, out int result)
    {
        if (TryToLong(value, out var parsed) && parsed is >= int.MinValue and <= int.MaxValue)
        {
            result = (int)parsed;
            return true;
        }

        result = 0;
        return false;
    }

    /// <summary>尝试把值转换为 double。</summary>
    public static bool TryToDouble(object? value, out double result)
    {
        switch (value)
        {
            case sbyte v: result = v; return true;
            case byte v: result = v; return true;
            case short v: result = v; return true;
            case ushort v: result = v; return true;
            case int v: result = v; return true;
            case uint v: result = v; return true;
            case long v: result = v; return true;
            case ulong v: result = v; return true;
            case float v: result = v; return true;
            case double v: result = v; return true;
            case decimal v: result = (double)v; return true;
            case char v: result = v; return true;
            case bool v: result = v ? 1 : 0; return true;
            default:
                result = 0;
                return false;
        }
    }

    /// <summary>把用户提供的索引规范化为 0 起始下标（负数从末尾计数）。</summary>
    public static int NormalizeIndex(int index, int length) => index < 0 ? length + index : index;

    /// <summary>按语言语义格式化字符串字面量值（处理常见转义序列）。</summary>
    public static string UnescapeStringLiteral(string value) =>
        value.Replace("\\n", "\n")
            .Replace("\\t", "\t")
            .Replace("\\r", "\r")
            .Replace("\\\\", "\\");

    private static IEnumerable<int> EnumerateSlice(int length, int? start, int? end, int step)
    {
        if (step > 0)
        {
            var from = start is null ? 0 : start.Value < 0 ? length + start.Value : start.Value;
            var to = end is null ? length : end.Value < 0 ? length + end.Value : end.Value;
            from = Math.Max(0, Math.Min(from, length));
            to = Math.Max(0, Math.Min(to, length));

            for (var i = from; i < to; i += step)
            {
                yield return i;
            }

            yield break;
        }

        var reverseFrom = start is null ? length - 1 : start.Value < -1 ? length + start.Value : start.Value;
        var reverseTo = end is null ? -1 : end.Value < -1 ? length + end.Value : end.Value;
        reverseFrom = Math.Min(reverseFrom, length - 1);

        for (var i = reverseFrom; i > reverseTo && i >= 0 && i < length; i += step)
        {
            yield return i;
        }
    }

    private static string StripTypeArguments(string typeName)
    {
        var genericIndex = typeName.IndexOf('<');
        return genericIndex > 0 ? typeName[..genericIndex].Trim() : typeName;
    }
}
