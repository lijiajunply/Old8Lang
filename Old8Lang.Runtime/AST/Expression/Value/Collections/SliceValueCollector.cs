using Old8Lang.Error;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 列表与元组共用的切片求值（索引归一化与步长检查）。
/// </summary>
internal static class SliceValueCollector
{
    internal static List<LangValueType> Collect(IReadOnlyList<LangValueType> items, int start, int end, int step,
        LangValueType owner)
    {
        var length = items.Count;
        var result = new List<LangValueType>();

        if (step > 0)
        {
            // 正向切片
            if (start < 0) start += length;
            if (end < 0) end += length;

            start = Math.Max(0, Math.Min(start, length));
            end = Math.Max(0, Math.Min(end, length));

            for (int i = start; i < end; i += step)
            {
                result.Add(items[i]);
            }
        }
        else if (step < 0)
        {
            // 反向切片：-1 保留为「到开头之前」的特殊值
            if (start < -1) start += length;
            if (end < -1) end += length;

            if (start >= length) start = length - 1;
            if (start < -1) start = -1;
            if (end >= length) end = length - 1;

            for (int i = start; i > end; i += step)
            {
                result.Add(items[i]);
            }
        }
        else
        {
            throw new InvalidOperationError(owner, "切片步长不能为0");
        }

        return result;
    }
}