using System.Collections;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Execution;

/// <summary>
/// <c>[head, ..tail] &lt;- 来源</c> 的共享运行期支持：
/// 校验来源为有限数组/列表、检查最低长度，并一次性取出定长元素与独立浅拷贝的尾部列表。
/// 解释器直接按语言值实现同一语义；IL/VM 通过本入口保持行为一致。
/// </summary>
public static class RestDestructuringRuntime
{
    /// <summary>
    /// 暂存解构结果：前 <paramref name="fixedCount"/> 个槽位是定长元素，
    /// 最后一个槽位是尾部独立浅拷贝列表；<paramref name="captureTail"/> 为 false 时该槽位为 null（不建容器）。
    /// </summary>
    public static object?[] Stage(object? value, int fixedCount, bool captureTail)
    {
        if (!TryGetItems(value, out var items))
        {
            throw new TypeError(new SourcePosition(), "数组解构赋值右侧必须是数组或列表类型");
        }

        if (items.Count < fixedCount)
        {
            throw new InvalidOperationError(new SourcePosition(),
                $"数组解构赋值元素不足：需要至少 {fixedCount} 个，实际 {items.Count} 个");
        }

        var staged = new object?[fixedCount + 1];
        for (var index = 0; index < fixedCount; index++)
        {
            staged[index] = items[index];
        }

        if (captureTail)
        {
            var tail = new List<object?>(items.Count - fixedCount);
            for (var index = fixedCount; index < items.Count; index++)
            {
                tail.Add(items[index]);
            }

            staged[fixedCount] = tail;
        }

        return staged;
    }

    private static bool TryGetItems(object? value, out IReadOnlyList<object?> items)
    {
        switch (value)
        {
            case ListLangValue list:
                items = list.Values;
                return true;

            case ArrayLangValue array:
                items = array.RunResult;
                return true;

            case object?[] objectArray:
                items = objectArray;
                return true;

            case List<object?> objectList:
                items = objectList;
                return true;

            case IList rawList:
                var copy = new List<object?>(rawList.Count);
                for (var index = 0; index < rawList.Count; index++)
                {
                    copy.Add(rawList[index]);
                }

                items = copy;
                return true;

            default:
                items = Array.Empty<object?>();
                return false;
        }
    }
}
