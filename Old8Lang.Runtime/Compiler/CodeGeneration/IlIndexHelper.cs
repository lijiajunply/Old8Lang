using System.Collections;
using System.Runtime.CompilerServices;
using Old8Lang.Error;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Compiler.CodeGeneration;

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
            _ => throw new InvalidOperationException(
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
        if (collection is Old8Lang.Runtime.LangObject langObj)
            return langObj._getitem(key);
        if (collection is DictionaryLangValue languageDictionary)
            return IlValueBridge.Unwrap(languageDictionary.Get(IlValueBridge.Wrap(key)));
        if (collection is IDictionary dictionary)
        {
            return dictionary[key!];
        }

        if (key is int index)
        {
            return GetObjectItem(collection, index);
        }

        throw new InvalidOperationException(
            $"类型 '{collection?.GetType().Name ?? "null"}' 不支持键类型 '{key?.GetType().Name ?? "null"}' 的索引访问");
    }

    /// <summary>
    /// 写入静态类型未知的集合，并返回实际承载写入结果的集合。
    /// 空列表以非整数键首次写入时会提升为字典，保留空花括号的延迟类型语义。
    /// </summary>
    public static object SetObjectItem(object? collection, object? key, object? value)
    {
        if (collection is Old8Lang.Runtime.LangObject langObj)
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

        if (collection is IList list)
        {
            if (key is int index)
            {
                list[NormalizeChecked(index, list.Count)] = value;
                return collection;
            }

            if (list.Count == 0)
            {
                var dictionaryResult = new Dictionary<object, object>
                {
                    [key!] = value!
                };
                return dictionaryResult;
            }

            throw new InvalidOperationException(
                $"不能用 {key?.GetType().Name ?? "null"} 索引非空列表");
        }

        throw new InvalidOperationException(
            $"类型 '{collection?.GetType().Name ?? "null"}' 不支持索引赋值");
    }
}
