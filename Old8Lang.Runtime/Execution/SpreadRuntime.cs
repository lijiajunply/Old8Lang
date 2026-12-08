using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Execution;

/// <summary>
/// 数组/列表字面量展开 <c>...items</c> 的共享运行期语义：
/// 只接受数组或列表来源，按元素顺序浅拷贝追加。
/// </summary>
public static class SpreadRuntime
{
    /// <summary>把展开来源的元素追加到语言值列表。</summary>
    public static void AppendValueList(List<LangValueType> target, LangValueType source)
    {
        switch (source)
        {
            case ArrayLangValue array:
                EnsureCapacity(target.Count, array.RunResult.Length);
                target.AddRange(array.RunResult);
                break;
            case ListLangValue list:
                EnsureCapacity(target.Count, list.Values.Count);
                target.AddRange(list.Values);
                break;
            default:
                throw new TypeError(new SourcePosition(),
                    $"展开语法 '...' 只支持数组或列表，但得到 {source.TypeToString()}");
        }
    }

    /// <summary>把展开来源的元素追加到 IL/VM 后端的 object 列表。</summary>
    public static void AppendObjectList(List<object?> target, object? source)
    {
        switch (source)
        {
            case null:
                throw new TypeError(new SourcePosition(), "展开语法 '...' 只支持数组或列表，但得到 null");
            case object?[] objectArray:
                EnsureCapacity(target.Count, objectArray.Length);
                target.AddRange(objectArray);
                break;
            case List<object?> objectList:
                EnsureCapacity(target.Count, objectList.Count);
                target.AddRange(objectList);
                break;
            case List<LangValueType> valueList:
                EnsureCapacity(target.Count, valueList.Count);
                foreach (var value in valueList)
                    target.Add(value);
                break;
            case ArrayLangValue array:
                EnsureCapacity(target.Count, array.RunResult.Length);
                foreach (var value in array.RunResult)
                    target.Add(value);
                break;
            case ListLangValue list:
                EnsureCapacity(target.Count, list.Values.Count);
                foreach (var value in list.Values)
                    target.Add(value);
                break;
            case System.Collections.IList rawList:
                EnsureCapacity(target.Count, rawList.Count);
                foreach (var value in rawList)
                    target.Add(value);
                break;
            default:
                throw new TypeError(new SourcePosition(),
                    $"展开语法 '...' 只支持数组或列表，但得到 {source.GetType().Name}");
        }
    }

    /// <summary>展开按增量累计检查，既不提前求值后续来源，也不依赖 List 扩容时的溢出行为。</summary>
    private static void EnsureCapacity(int existingCount, int sourceCount)
    {
        if (sourceCount > Array.MaxLength - existingCount)
        {
            throw new OutOfMemoryError(new SourcePosition(), "展开后集合元素数超过数组长度上限");
        }
    }
}
