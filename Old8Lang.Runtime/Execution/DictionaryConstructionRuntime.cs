using System.Collections;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Execution;

/// <summary>
/// 字典字面量展开与字典推导式的共享运行期语义：按迭代顺序浅复制，后写覆盖旧值并保留首次插入位置。
/// </summary>
public static class DictionaryConstructionRuntime
{
    /// <summary>解释器字典写入：重复键覆盖旧值、保留首次插入位置。</summary>
    public static void SetInterpreterEntry(DictionaryLangValue target, LangValueType key, LangValueType value)
    {
        target.EnsureMutable("字典字面量写入");
        var existing = target.Value.FindIndex(entry => entry.Key.Equal(key));
        if (existing >= 0)
        {
            target.Value[existing] = (key, value);
            if (existing < target.Tuples.Count)
                target.Tuples[existing] = new TupleLangValue(key, value, target.Position);
            return;
        }

        target.Value.Add((key, value));
        target.Tuples.Add(new TupleLangValue(key, value, target.Position));
    }

    /// <summary>解释器字典展开：来源必须是另一个字典且非 null。</summary>
    public static void AppendInterpreterSpread(DictionaryLangValue target, LangValueType? source, SourcePosition position)
    {
        if (source is null or NullLangValue)
            throw new TypeError(position, "字典展开 '...' 的来源不能为 null");
        if (source is not DictionaryLangValue dictionary)
            throw new TypeError(position, $"字典展开 '...' 只支持字典，但得到 {source.TypeToString()}");

        foreach (var (key, value) in dictionary.Value.ToList())
            SetInterpreterEntry(target, key, value);
    }

    /// <summary>IL/VM 原生字典写入。</summary>
    public static void SetObjectEntry(IDictionary target, object? key, object? value, SourcePosition position)
    {
        if (key is null or NullLangValue)
            throw new InvalidOperationError(position, "字典的键不能为 null");
        target[key] = value;
    }

    /// <summary>IL/VM 原生字典展开：支持原生字典与解释器字典值，null/其他类型报类型错误。</summary>
    public static void AppendObjectSpread(IDictionary target, object? source, SourcePosition position)
    {
        if (source is null or NullLangValue)
            throw new TypeError(position, "字典展开 '...' 的来源不能为 null");

        switch (source)
        {
            case DictionaryLangValue dictionary:
                foreach (var (key, value) in dictionary.Value.ToList())
                    SetObjectEntry(target, key, value, position);
                return;
            case IDictionary rawDictionary:
                foreach (DictionaryEntry entry in rawDictionary)
                    SetObjectEntry(target, entry.Key, entry.Value, position);
                return;
            default:
                throw new TypeError(position, $"字典展开 '...' 只支持字典，但得到 {source.GetType().Name}");
        }
    }

    public static IDictionary CreateObjectDictionary() => new Dictionary<object, object?>();
}
