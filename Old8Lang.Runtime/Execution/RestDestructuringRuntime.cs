using System.Collections;
using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Runtime;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.TypeSystem;

namespace Old8Lang.Execution;

/// <summary>
/// 数组/元组解构的共享运行期支持：
/// <c>[head, ..tail] &lt;- 来源</c> 校验最低长度并一次性取出定长元素与独立浅拷贝的尾部列表；
/// 定长解构 <c>[a, b] &lt;- 来源</c> 先把所有元素取齐再写回目标，保证长度不足时三个模式都
/// 「校验失败不改任何目标」。
/// </summary>
public static class RestDestructuringRuntime
{
    /// <summary>定长数组解构暂存；IL/VM 调用点没有 AST 节点，错误只带默认位置。</summary>
    public static object?[] StageArrayFixed(object? value, int fixedCount) =>
        StageArrayFixed(value, fixedCount, null, false);

    /// <summary>
    /// 定长数组解构 <c>[a, b] &lt;- 来源</c> 的暂存：来源必须是数组/列表且元素数不少于
    /// <paramref name="fixedCount"/>，否则抛语言错误（先校验、后返回），调用方拿到完整数组后
    /// 才逐个写回目标，因此失败时不会出现部分写入。
    /// </summary>
    public static object?[] StageArrayFixed(object? value, int fixedCount, IOldLangTree? node = null,
        bool unwrapValues = false)
    {
        if (!TryGetItems(value, out var items))
        {
            throw node is null
                ? new TypeError(new SourcePosition(), "数组解构赋值右侧必须是数组或列表类型")
                : new TypeError(node, "数组解构赋值右侧必须是数组或列表类型");
        }

        if (items.Count < fixedCount)
        {
            var message = $"数组解构赋值元素不足：需要 {fixedCount} 个，实际 {items.Count} 个";
            throw node is null
                ? new InvalidOperationError(new SourcePosition(), message)
                : new InvalidOperationError(node, message);
        }

        return TakeFixed(items, fixedCount, unwrapValues);
    }

    /// <summary>定长元组解构暂存；IL/VM 调用点没有 AST 节点，错误只带默认位置。</summary>
    public static object?[] StageTupleFixed(object? value, int fixedCount) =>
        StageTupleFixed(value, fixedCount, null, false);

    /// <summary>
    /// 定长元组解构 <c>(a, b) &lt;- 来源</c> 的暂存：来源可以是元组、数组/列表或任意
    /// <see cref="ITuple"/>，元素数不足时按「索引越界」报错，同样先校验后写回。
    /// </summary>
    public static object?[] StageTupleFixed(object? value, int fixedCount, IOldLangTree? node = null,
        bool unwrapValues = false)
    {
        if (RecordRuntime.TryGetRecordPositionalItems(value, out var recordItems, out var recordName))
        {
            if (recordItems.Count != fixedCount)
            {
                var message = $"record 解构项数不一致：{recordName} 有 {recordItems.Count} 个主字段，模式有 {fixedCount} 项";
                throw node is null
                    ? new InvalidOperationError(new SourcePosition(), message)
                    : new InvalidOperationError(node, message);
            }

            return TakeFixed(recordItems, fixedCount, unwrapValues);
        }

        if (!TryGetTupleItems(value, out var items))
        {
            throw node is null
                ? new TypeError(new SourcePosition(), "元组解构赋值右侧必须是可索引的集合")
                : new TypeError(node, "元组解构赋值右侧必须是可索引的集合");
        }

        if (items.Count < fixedCount)
        {
            var message = $"元组解构赋值索引 {items.Count} 超出范围";
            throw node is null
                ? new InvalidOperationError(new SourcePosition(), message)
                : new InvalidOperationError(node, message);
        }

        return TakeFixed(items, fixedCount, unwrapValues);
    }

    private static object?[] TakeFixed(IReadOnlyList<object?> items, int fixedCount, bool unwrapValues)
    {
        var staged = new object?[fixedCount];
        for (var index = 0; index < fixedCount; index++)
        {
            var item = items[index];
            // 嵌套元组保留 TupleLangValue：解包会转成 object?[] 并丢失命名字段（如 inner.k 需要字段名）。
            staged[index] = unwrapValues && item is LangValueType languageValue
                ? languageValue is TupleLangValue ? languageValue : IlValueBridge.Unwrap(languageValue)
                : item;
        }

        return staged;
    }

    /// <summary>
    /// 解构写回前按目标声明注解校验一个已取齐的元素（与解释器/VM 的赋值类型守卫一致）。
    /// </summary>
    /// <remarks>
    /// 定长数组/元组解构在写任何目标之前逐项调用本方法，任一不匹配即抛 TYPE_ERROR，
    /// 因此带注解目标的类型错误是可捕获的语言错误，而不是宿主转换异常，也不会部分写入。
    /// </remarks>
    public static object? ValidateFixedTarget(object? value, string annotation, string variableName,
        SourcePosition position)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return value;
        return Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(
            value, annotation, variableName, position);
    }

    private static bool TryGetTupleItems(object? value, out IReadOnlyList<object?> items)
    {
        switch (value)
        {
            // TupleLangValue / ListLangValue / ArrayLangValue 都实现 ILangList
            case ILangList languageList:
                items = [.. languageList.GetItems().Cast<object?>()];
                return true;

            case ITuple tuple:
                var tupleItems = new object?[tuple.Length];
                for (var index = 0; index < tuple.Length; index++)
                {
                    tupleItems[index] = tuple[index];
                }

                items = tupleItems;
                return true;

            default:
                return TryGetItems(value, out items);
        }
    }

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
                items = [];
                return false;
        }
    }
}
