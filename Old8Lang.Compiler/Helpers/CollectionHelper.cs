namespace Old8Lang.Compiler.Helpers;

/// <summary>
/// 集合操作辅助类，提供 IL 模式下集合操作的实际实现
/// </summary>
/// <remarks>
/// 该类将被编译后的IL代码调用，提供与解释模式相同的集合操作功能。
/// 所有方法都是静态的，以便在IL代码中直接调用。
/// </remarks>
public static class CollectionHelper
{
    /// <summary>
    /// 对数组执行切片操作
    /// </summary>
    /// <param name="hasEnd">参数。</param>
    /// <param name="hasStart">参数。</param>
    /// <param name="array">源数组</param>
    /// <param name="start">起始索引</param>
    /// <param name="end">结束索引</param>
    /// <param name="step">步长</param>
    /// <returns>切片后的新数组</returns>
    public static object[] SliceArray(object[] array, int start, int end, int step, bool hasStart = true,
        bool hasEnd = true)
    {
        var length = array.Length;
        ResolveOpenBounds(length, ref start, ref end, step, hasStart, hasEnd);
        var result = new List<object>();

        if (step > 0)
        {
            // 正向切片
            if (start < 0) start += length;
            if (end < 0) end += length;

            start = Math.Max(0, Math.Min(start, length));
            end = Math.Max(0, Math.Min(end, length));

            for (int i = start; i < end; i += step)
            {
                result.Add(array[i]);
            }
        }
        else if (step < 0)
        {
            // 反向切片
            if (start < -1) start += length;
            if (end < -1) end += length;

            // 设置边界
            if (start >= length) start = length - 1;
            if (start < -1) start = -1;
            if (end >= length) end = length - 1;

            for (int i = start; i > end; i += step)
            {
                result.Add(array[i]);
            }
        }
        else
        {
            throw new InvalidOperationException("切片步长不能为0");
        }

        return [.. result];
    }

    /// <summary>
    /// 对列表执行切片操作
    /// </summary>
    /// <param name="hasEnd">参数。</param>
    /// <param name="hasStart">参数。</param>
    /// <param name="list">源列表</param>
    /// <param name="start">起始索引</param>
    /// <param name="end">结束索引</param>
    /// <param name="step">步长</param>
    /// <returns>切片后的新列表</returns>
    public static List<object> SliceList(List<object> list, int start, int end, int step, bool hasStart = true,
        bool hasEnd = true)
    {
        var length = list.Count;
        ResolveOpenBounds(length, ref start, ref end, step, hasStart, hasEnd);
        var result = new List<object>();

        if (step > 0)
        {
            // 正向切片
            if (start < 0) start += length;
            if (end < 0) end += length;

            start = Math.Max(0, Math.Min(start, length));
            end = Math.Max(0, Math.Min(end, length));

            for (int i = start; i < end; i += step)
            {
                result.Add(list[i]);
            }
        }
        else if (step < 0)
        {
            // 反向切片
            if (start < -1) start += length;
            if (end < -1) end += length;

            // 设置边界
            if (start >= length) start = length - 1;
            if (start < -1) start = -1;
            if (end >= length) end = length - 1;

            for (int i = start; i > end; i += step)
            {
                result.Add(list[i]);
            }
        }
        else
        {
            throw new InvalidOperationException("切片步长不能为0");
        }

        return result;
    }

    private static void ResolveOpenBounds(int length, ref int start, ref int end, int step, bool hasStart, bool hasEnd)
    {
        // 省略边界时按步长方向补默认值：反向切片从末尾向 -1（开头之前）走。
        if (step >= 0)
        {
            if (!hasStart) start = 0;
            if (!hasEnd) end = length;
        }
        else
        {
            if (!hasStart) start = length - 1;
            if (!hasEnd) end = -1;
        }
    }

    /// <summary>
    /// 通用切片操作，自动识别集合类型
    /// </summary>
    /// <param name="hasEnd">参数。</param>
    /// <param name="hasStart">参数。</param>
    /// <param name="collection">源集合（数组或列表）</param>
    /// <param name="start">起始索引</param>
    /// <param name="end">结束索引</param>
    /// <param name="step">步长</param>
    /// <returns>切片后的新集合</returns>
    public static object Slice(object collection, int start, int end, int step, bool hasStart, bool hasEnd)
    {
        if (collection is object[] array)
        {
            return SliceArray(array, start, end, step, hasStart, hasEnd);
        }
        else if (collection is List<object> list)
        {
            return SliceList(list, start, end, step, hasStart, hasEnd);
        }
        else if (collection is string str)
        {
            var chars = str.ToCharArray().Cast<object>().ToArray();
            var sliced = SliceArray(chars, start, end, step, hasStart, hasEnd);
            return new string([.. sliced.Select(c => (char)c)]);
        }
        else if (collection is System.Runtime.CompilerServices.ITuple tuple)
        {
            var items = new object[tuple.Length];
            for (int i = 0; i < tuple.Length; i++)
            {
                items[i] = tuple[i]!;
            }
            // 元组切片仍然产出元组：解释器/VM 保留 (…) 形态，
            // IL 侧返回原生 ValueTuple，避免退化成按数组格式 [..] 显示。
            return CreateNativeTuple(SliceArray(items, start, end, step, hasStart, hasEnd));
        }
        else
        {
            throw new InvalidOperationException($"不支持的切片类型: {collection.GetType().Name}");
        }
    }

    /// <summary>
    /// 用切片后的元素构造原生 <see cref="ValueTuple"/>（元组切片保持元组形态）。
    /// </summary>
    /// <remarks>
    /// 元素类型按运行期值决定（<c>null</c> 记为 <see cref="object"/>），
    /// 与 <c>TupleLangValue.CreateValueTupleStatic</c> 的口径一致；超过 7 个元素时递归构造 Rest。
    /// </remarks>
    private static object CreateNativeTuple(object?[] items)
    {
        if (items.Length == 0)
        {
            return new ValueTuple();
        }

        if (items.Length > 7)
        {
            var rest = CreateNativeTuple([.. items.Skip(7)]);
            var args = new object?[8];
            Array.Copy(items, args, 7);
            args[7] = rest;

            var types = args.Select(value => value?.GetType() ?? typeof(object)).ToArray();
            types[7] = rest.GetType();

            var tupleType = typeof(ValueTuple<,,,,,,,>).MakeGenericType(types);
            return Activator.CreateInstance(tupleType, args)!;
        }

        var itemTypes = items.Select(value => value?.GetType() ?? typeof(object)).ToArray();
        var genericType = items.Length switch
        {
            1 => typeof(ValueTuple<>),
            2 => typeof(ValueTuple<,>),
            3 => typeof(ValueTuple<,,>),
            4 => typeof(ValueTuple<,,,>),
            5 => typeof(ValueTuple<,,,,>),
            6 => typeof(ValueTuple<,,,,,>),
            _ => typeof(ValueTuple<,,,,,,>)
        };

        return Activator.CreateInstance(genericType.MakeGenericType(itemTypes), items)!;
    }
}
