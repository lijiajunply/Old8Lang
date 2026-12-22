using System.Collections;
using System.Runtime.CompilerServices;
using Old8Lang.Error;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// IL 模式索引访问的运行期辅助方法。
/// </summary>
/// <remarks>
/// 解释器（<c>ListLangValue</c> / <c>ArrayLangValue</c> / <c>StringLangValue</c> /
/// <c>TupleLangValue</c>）与虚拟机都支持负索引（<c>-1</c> 表示最后一个元素），
/// 而 .NET 的 <see cref="IList"/> 索引器、<see cref="Array.GetValue(int)"/>、
/// <see cref="string.Chars"/> 和 <see cref="ITuple"/> 索引器只接受非负下标。
/// IL 生成前无法得知集合长度，因此把下标归一化与越界检查放到这些静态方法里做，
/// 保证三种模式行为一致，并且越界时抛语言层的 <see cref="IndexError"/>。
/// </remarks>
public static class IlIndexHelper
{
    /// <summary>读取解构右侧的元素，限制为语言的序列或元组。</summary>
    public static object? GetDestructuringItem(object? value, int index)
    {
        if (value is ILangList languageList)
        {
            var items = languageList.GetItems().ToList();
            if (index >= items.Count)
                throw new InvalidOperationError(default(SourcePosition), $"元组解构赋值索引 {index} 超出范围");
            return IlValueBridge.Unwrap(items[index]);
        }

        var count = value switch
        {
            Array array => array.Length,
            IList list => list.Count,
            ITuple tuple => tuple.Length,
            _ => -1
        };
        if (count < 0)
            throw new TypeError(default(SourcePosition), "元组解构赋值右侧必须是可索引的集合");
        if (index >= count)
            throw new InvalidOperationError(default(SourcePosition), $"元组解构赋值索引 {index} 超出范围");
        return GetObjectItem(value, index);
    }

    /// <summary>
    /// 把负索引归一化为从 0 开始的下标；非负索引原样返回。
    /// </summary>
    public static int Normalize(int index, int length)
    {
        return index < 0 ? index + length : index;
    }

    /// <summary>
    /// 归一化并检查范围，越界时抛 <see cref="IndexError"/>。
    /// </summary>
    private static int NormalizeChecked(int index, int length)
    {
        var normalized = Normalize(index, length);
        if (normalized < 0 || normalized >= length)
        {
            throw new IndexError(default(SourcePosition), index, length);
        }

        return normalized;
    }

    /// <summary>
    /// 读取列表元素（支持任意实现 <see cref="IList"/> 的集合，包括 <c>List&lt;T&gt;</c>）。
    /// </summary>
    public static object? GetListItem(IList list, int index)
    {
        return list[NormalizeChecked(index, list.Count)];
    }

    /// <summary>
    /// 读取数组元素。
    /// </summary>
    public static object? GetArrayItem(Array array, int index)
    {
        return array.GetValue(NormalizeChecked(index, array.Length));
    }

    /// <summary>
    /// 读取字符串字符。
    /// </summary>
    public static char GetStringChar(string text, int index)
    {
        return text[NormalizeChecked(index, text.Length)];
    }

    /// <summary>
    /// 读取元组元素。
    /// </summary>
    public static object? GetTupleItem(ITuple tuple, int index)
    {
        return tuple[NormalizeChecked(index, tuple.Length)];
    }

    /// <summary>
    /// 计算编译期已知的 <see cref="System.ValueTuple"/> 类型元素个数（含 Rest 链）。
    /// </summary>
    public static int GetValueTupleLength(Type tupleType)
    {
        if (tupleType.FullName?.StartsWith("System.ValueTuple") != true)
        {
            return 0;
        }

        var fields = tupleType.GetFields();
        if (fields.Length == 8 && fields[7].Name == "Rest")
        {
            return 7 + GetValueTupleLength(fields[7].FieldType);
        }

        return fields.Length;
    }

    /// <summary>
    /// 静态类型为 <c>object</c> 时的索引访问：按数组 → 列表 → 元组 → 字符串的顺序尝试。
    /// </summary>
    public static object? GetObjectItem(object? collection, int index)
    {
        return collection switch
        {
            // Array 也实现 IList，必须放在前面
            Array array => GetArrayItem(array, index),
            IList list => GetListItem(list, index),
            ITuple tuple => GetTupleItem(tuple, index),
            ILangList list => IlValueBridge.Unwrap(list.GetItems().ToList()[NormalizeChecked(index, list.GetLength())]),
            string text => GetStringChar(text, index),
            null => throw new NullReferenceError(default(SourcePosition), $"索引访问的目标为 null（索引 {index}）"),
            _ => throw new InvalidOperationError(new SourcePosition(),
                $"类型 '{collection.GetType().Name}' 不支持索引访问")
        };
    }

    /// <summary>
    /// 用运行期键读取静态类型未知的集合。字符串等非数值键仅用于字典；数值键沿用
    /// 列表、数组、元组和字符串的负索引规则。
    /// </summary>
    /// <summary>
    /// 读取原生字典；键不存在时抛语言 <see cref="KeyError"/>（KEY_ERROR），
    /// 与解释器 / 虚拟机一致，而不是 CLR <see cref="KeyNotFoundException"/>。
    /// </summary>
    public static object? GetDictionaryItem(IDictionary dictionary, object? key)
    {
        var actualKey = key ?? "null";
        if (dictionary.Contains(actualKey))
        {
            return dictionary[actualKey];
        }

        throw new KeyError(new SourcePosition(), actualKey);
    }

    public static object? GetDynamicObjectItem(object? collection, object? key)
    {
        if (collection is LangObject langObj)
            return langObj._getitem(key);
        if (collection is DictionaryLangValue languageDictionary)
            return IlValueBridge.Unwrap(languageDictionary.Get(IlValueBridge.Wrap(key)));
        if (collection is IDictionary dictionary)
        {
            // 非泛型 IDictionary 的索引器在键缺失时返回 null，不能当作语言 null；
            // 与静态字典分支一致，缺失键抛语言 KEY_ERROR。
            var actualKey = key ?? "null";
            if (dictionary.Contains(actualKey))
                return dictionary[actualKey];
            throw new KeyError(new SourcePosition(), actualKey.ToString() ?? "null");
        }

        if (key is int index)
        {
            return GetObjectItem(collection, index);
        }

        throw new InvalidOperationError(new SourcePosition(),
            $"类型 '{collection?.GetType().Name ?? "null"}' 不支持键类型 '{key?.GetType().Name ?? "null"}' 的索引访问");
    }

    /// <summary>
    /// 把运行期索引键转成非负下标并做范围检查；键不是整数时抛语言层
    /// <see cref="TypeError"/>。消息与解释器列表索引赋值（<c>ListLangValue.Set</c>）
    /// 完全一致，保证三模式同码同文案。
    /// </summary>
    private static int NormalizeKey(object? key, int length)
    {
        var index = key switch
        {
            int value => value,
            long value when value is >= int.MinValue and <= int.MaxValue => (int)value,
            _ => throw new TypeError(default(SourcePosition), "IntValue", GetLanguageTypeName(key))
        };
        return NormalizeChecked(index, length);
    }

    /// <summary>
    /// 校验索引键必须是整数（<c>int</c> 或落在 int 范围内的 <c>long</c>）。
    /// 非整数键抛 <see cref="TypeError"/>：类型不匹配: 期望 IntValue，但得到 XxxLangValue。
    /// </summary>
    public static int ToIntIndexKey(object? key)
    {
        return key switch
        {
            int index => index,
            long index when index is >= int.MinValue and <= int.MaxValue => (int)index,
            _ => throw new TypeError(default(SourcePosition), "int", GetLanguageTypeName(key), "索引类型不匹配")
        };
    }

    private static string GetLanguageTypeName(object? value)
    {
        return value switch
        {
            null => nameof(NullLangValue),
            LangValueType langValue => langValue.GetType().Name,
            int or short or byte or sbyte or ushort => nameof(IntLangValue),
            long or uint or ulong => nameof(IntLangValue),
            double or float or decimal => nameof(DoubleLangValue),
            bool => nameof(BoolLangValue),
            string => nameof(StringLangValue),
            char => nameof(CharLangValue),
            Array => nameof(ArrayLangValue),
            IList => nameof(ListLangValue),
            IDictionary => nameof(DictionaryLangValue),
            _ => value.GetType().Name
        };
    }

    /// <summary>
    /// 写入列表元素（支持负索引）；索引键不是整数时抛 <see cref="TypeError"/>。
    /// </summary>
    public static void SetListItem(IList list, object? key, object? value)
    {
        list[NormalizeKey(key, list.Count)] = value;
    }

    /// <summary>
    /// 写入数组元素（支持负索引）；索引键不是整数时抛 <see cref="TypeError"/>。
    /// </summary>
    public static void SetArrayItem(Array array, object? key, object? value)
    {
        array.SetValue(value, NormalizeKey(key, array.Length));
    }

    /// <summary>
    /// 写入静态类型未知的集合，并返回实际承载写入结果的集合。
    /// 列表/数组只接受整数下标（与解释器一致），非整数键一律抛 <see cref="TypeError"/>，
    /// 不再把空列表按非整数键提升为字典。
    /// </summary>
    public static object SetObjectItem(object? collection, object? key, object? value)
    {
        if (collection is LangObject langObj)
        {
            langObj._setitem(key, value);
            return collection;
        }

        // 语言集合（ListLangValue / ArrayLangValue …）：索引与值都包成语言值后交给
        // ILangList.Set，与解释器的写入路径（含元素类型转换）保持一致。
        if (collection is ILangList langList)
        {
            langList.Set(IlValueBridge.Wrap(key), IlValueBridge.Wrap(value));
            return collection;
        }

        if (collection is IDictionary dictionary)
        {
            dictionary[key!] = value;
            return collection;
        }

        if (collection is Array array)
        {
            array.SetValue(value, NormalizeKey(key, array.Length));
            return collection;
        }

        if (collection is IList list)
        {
            list[NormalizeKey(key, list.Count)] = value;
            return collection;
        }

        throw new TypeError(default(SourcePosition),
            $"类型 '{GetLanguageTypeName(collection)}' 不支持索引赋值");
    }
}
