using System.Runtime.CompilerServices;
using Old8Lang.Execution;

namespace Old8Lang.Runtime;

/// <summary>
/// 虚拟机元组的形状登记表：记录元组的**直接元素**，供取值/计数/显示等路径还原真实结构。
/// </summary>
/// <remarks>
/// 虚拟机把多元元组编码成右嵌套的 <c>Tuple&lt;object?, object?&gt;</c>（<c>(1, 2, 3)</c> 实为
/// <c>(1, (2, 3))</c>）。这种编码本身有歧义：末元素恰好也是元组时，<c>((1, 2), 3)</c> 与
/// <c>(1, 2, 3)</c> 的对象图看不出「嵌套脊」和「真实嵌套元组」的区别，于是深层索引、<c>Count()</c>、
/// <c>ToDict()</c>、显示格式都会把内层元组摊平。
///
/// 因此元组构造点把直接元素登记进来：取值路径优先按登记的形状解，只有未登记的元组
/// （外部 .NET 代码或 IL 侧传进来的元组）才回退到旧的「沿 Item2 展开」启发式。
/// 元组不可变，形状登记一次长期有效；弱键不会延长元组生命周期。
/// </remarks>
public static class VmTupleShape
{
    /// <summary>
    /// 登记元组的直接元素并返回该元组，便于在构造点链式调用。
    /// </summary>
    /// <param name="tuple">虚拟机元组</param>
    /// <param name="elements">直接元素（调用方此后不得修改该数组）</param>
    public static object Register(object tuple, object?[] elements)
    {
        // 统一登记到 TupleElementStore：调试器与宿主观察读的是同一份形状。
        TupleElementStore.Register(tuple, elements);
        return tuple;
    }

    /// <summary>
    /// 按虚拟机编码构造元组并登记直接元素：<c>(1, 2, 3)</c> → 右嵌套 <c>(1, (2, 3))</c>。
    /// </summary>
    /// <remarks>
    /// 0 元组 / 1 元组沿用历史占位编码 <c>(null, null)</c> / <c>(x, null)</c>，
    /// 真实元素个数由登记的形状给出，所以占位的 null 不会被当成元素。
    /// </remarks>
    public static object FromElements(object?[] elements)
    {
        var tuple = elements.Length switch
        {
            0 => new Tuple<object?, object?>(null, null),
            1 => new Tuple<object?, object?>(elements[0], null),
            2 => new Tuple<object?, object?>(elements[0], elements[1]),
            _ => ChainFrom(elements)
        };

        return Register(tuple, elements);
    }

    private static object ChainFrom(object?[] elements)
    {
        object current = new Tuple<object?, object?>(elements[^2], elements[^1]);
        for (var i = elements.Length - 3; i >= 0; i--)
        {
            current = new Tuple<object?, object?>(elements[i], current);
        }

        return current;
    }

    /// <summary>
    /// 取元组的直接元素。已登记的元组精确还原；未登记的元组回退到旧编码启发式。
    /// </summary>
    /// <returns>该值不是元组时返回 <c>false</c></returns>
    public static bool TryGetElements(object? value, out object?[] elements)
    {
        if (TupleElementStore.TryGetElements(value, out var registered))
        {
            elements = registered;
            return true;
        }

        if (value is ITuple nativeTuple)
        {
            elements = DecodeUnregistered(nativeTuple);
            return true;
        }

        elements = [];
        return false;
    }

    /// <summary>
    /// 元组的直接元素个数（不是右嵌套脊的长度）。
    /// </summary>
    public static int Count(object? value) =>
        TryGetElements(value, out var elements) ? elements.Length : 0;

    /// <summary>
    /// 未登记元组的旧式解码：沿 <c>Item2</c> 展开右嵌套元组，保留 null 语义。
    /// </summary>
    /// <remarks>
    /// 只有不是由虚拟机构造的元组（如 .NET 侧返回的 <c>Tuple</c>、IL 侧的 <c>ValueTuple</c>）会走到这里。
    /// <c>ValueTuple</c> 等本身扁平的类型按 <see cref="ITuple.Length"/> 逐项取出，不做展开。
    /// </remarks>
    private static object?[] DecodeUnregistered(ITuple tuple)
    {
        var type = tuple.GetType();
        var isVmEncoding = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Tuple<,>);
        if (!isVmEncoding)
        {
            var flat = new object?[tuple.Length];
            for (var i = 0; i < flat.Length; i++)
            {
                flat[i] = tuple[i];
            }

            return flat;
        }

        var item1 = tuple[0];
        var item2 = tuple.Length > 1 ? tuple[1] : null;
        if (item2 is ITuple nested && nested.GetType().IsGenericType &&
            nested.GetType().GetGenericTypeDefinition() == typeof(Tuple<,>))
        {
            var tail = DecodeUnregistered(nested);
            var merged = new object?[tail.Length + 1];
            merged[0] = item1;
            tail.CopyTo(merged, 1);
            return merged;
        }

        // (x, null) / (null, null) 是 1 元组 / 空元组的占位编码
        if (item2 is null)
        {
            return item1 is null ? [] : [item1];
        }

        return [item1, item2];
    }
}
