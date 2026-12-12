using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Execution;

/// <summary>
/// 切片赋值 <c>xs[start:end] &lt;- values</c> 的共享运行期支持。
/// </summary>
/// <remarks>
/// 解释模式走 <see cref="LangValueType"/> 上的 <see cref="ILangList.SetSlice"/>；
/// IL 与虚拟机模式里列表是 <see cref="List{T}"/>、数组是 CLR 数组、字符串是 <see cref="string"/>，
/// 没有 <see cref="ILangList"/> 包装，因此由本助手按解释器语义统一处理：
/// 列表允许等长替换、不等长插入与空右侧删除；数组只能等长替换；字符串不可写。
/// 步长必须为 1（0 与其它步长各自报错），越界按解释器口径先裁剪再替换。
/// 三种模式的错误码与消息保持一致。
/// </remarks>
public static class SliceAssignmentRuntime
{
    /// <summary>
    /// 把 <paramref name="values"/> 写入 <paramref name="collection"/> 的
    /// <c>[start, end)</c> 区间。<paramref name="hasStart"/> / <paramref name="hasEnd"/>
    /// 表示调用点是否显式给出边界，缺省时按 <c>0</c> 与集合长度补齐。
    /// </summary>
    public static void Assign(object? collection, int start, int end, int step, bool hasStart, bool hasEnd,
        object? values)
    {
        // 与解释器一致：先判集合是否可写，再校验步长。
        var isArray = collection is Array;
        var isList = !isArray && collection is IList;
        var isLangList = collection is ILangList;

        if (collection is string)
        {
            throw new InvalidOperationError(new SourcePosition(), "字符串是不可变类型，不支持切片赋值操作");
        }

        if (collection is null)
        {
            throw new InvalidOperationError(new SourcePosition(), "类型 'null' 不支持切片赋值操作");
        }

        if (!isArray && !isList && !isLangList)
        {
            throw new InvalidOperationError(new SourcePosition(),
                $"类型 '{DescribeType(collection)}' 不支持切片赋值操作");
        }

        if (step == 0)
        {
            throw new InvalidOperationError(new SourcePosition(), "切片步长不能为0");
        }

        if (step != 1)
        {
            throw new InvalidOperationError(new SourcePosition(),
                "切片赋值不支持步长参数。如果需要使用步长，请使用循环逐个赋值");
        }

        if (!TryGetItems(values, out var newValues))
        {
            throw new TypeError(new SourcePosition(), "ILangList", DescribeType(values),
                "切片赋值的右侧必须是列表、数组或其他可迭代类型");
        }

        var length = collection switch
        {
            ILangList langLength => langLength.GetLength(),
            Array arrayLength => arrayLength.Length,
            IList listLength => listLength.Count,
            _ => 0
        };

        // 省略边界时按解释器口径补默认值（起点 0、终点 length）。
        if (!hasStart) start = 0;
        if (!hasEnd) end = length;

        // 负数索引与边界裁剪、start > end 交换，与 ListLangValue.SetSlice 完全一致。
        if (start < 0) start += length;
        if (end < 0) end += length;

        start = Math.Max(0, Math.Min(start, length));
        end = Math.Max(0, Math.Min(end, length));

        if (start > end)
        {
            (start, end) = (end, start);
        }

        if (isLangList)
        {
            var langList = (ILangList)collection!;
            langList.SetSlice(start, end, newValues.Select(item => ToLangValue(item)));
            return;
        }

        if (isArray)
        {
            var array = (Array)collection!;
            var rangeLength = end - start;
            if (newValues.Count != rangeLength)
            {
                throw new InvalidOperationError(new SourcePosition(),
                    $"数组切片赋值不支持改变数组大小。要替换的范围长度为 {rangeLength}，但提供了 {newValues.Count} 个新值。" +
                    "如果需要改变大小，请使用列表类型 {...} 而不是数组类型 [...]");
            }

            for (var i = 0; i < rangeLength; i++)
            {
                array.SetValue(newValues[i], start + i);
            }

            return;
        }

        var list = (IList)collection!;
        var removeCount = end - start;
        for (var i = 0; i < removeCount; i++)
        {
            list.RemoveAt(start);
        }

        for (var i = 0; i < newValues.Count; i++)
        {
            list.Insert(start + i, newValues[i]);
        }
    }

    /// <summary>把切片右侧操作数统一取成元素序列；不是可迭代集合时返回 false。</summary>
    private static bool TryGetItems(object? values, out List<object?> items)
    {
        switch (values)
        {
            case null:
                items = [];
                return false;
            case string text:
                items = text.Select(ch => (object?)ch).ToList();
                return true;
            case ILangList langList:
                items = langList.GetItems().Select(item => (object?)item).ToList();
                return true;
            case Array array:
                items = new List<object?>(array.Length);
                foreach (var item in array)
                {
                    items.Add(item);
                }

                return true;
            case IList list:
                items = new List<object?>(list.Count);
                foreach (var item in list)
                {
                    items.Add(item);
                }

                return true;
            default:
                items = [];
                return false;
        }
    }

    private static LangValueType ToLangValue(object? item) => LangValueType.ObjToValue(item);

    private static string DescribeType(object? value)
    {
        if (value is null) return "null";
        if (value is LangValueType langValue) return langValue.GetType().Name;
        return value.GetType().Name;
    }
}
