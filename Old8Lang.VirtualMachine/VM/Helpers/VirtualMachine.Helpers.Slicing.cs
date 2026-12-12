using System.Collections;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VirtualMachine - 切片操作
/// </summary>
public partial class VirtualMachine
{
    private object SliceArray(Array array, int? startOpt, int? endOpt, int step)
    {
        var length = array.Length;
        ResolveSliceBounds(length, ref startOpt, ref endOpt, step);
        int start = startOpt!.Value;
        int end = endOpt!.Value;

        var result = new List<object?>();

        if (step > 0)
        {
            if (start < 0) start += length;
            if (end < 0) end += length;

            start = Math.Max(0, Math.Min(start, length));
            end = Math.Max(0, Math.Min(end, length));

            for (int i = start; i < end; i += step)
            {
                result.Add(array.GetValue(i));
            }
        }
        else
        {
            // 反向切片：只处理小于 -1 的负索引，-1 是「到开头之前」的哨兵
            if (start < -1) start += length;
            if (end < -1) end += length;

            if (start >= length) start = length - 1;
            if (start < -1) start = -1;
            if (end >= length) end = length - 1;

            for (int i = start; i > end; i += step)
            {
                result.Add(array.GetValue(i));
            }
        }

        return result.ToArray();
    }

    private static void ResolveSliceBounds(int length, ref int? start, ref int? end, int step)
    {
        // 省略边界时按步长方向补默认值：反向切片从末尾向 -1（开头之前）走。
        start ??= step > 0 ? 0 : length - 1;
        end ??= step > 0 ? length : -1;
    }

    /// <summary>
    /// 对列表执行切片操作
    /// </summary>

    private object SliceList(IList list, int? startOpt, int? endOpt, int step)
    {
        var length = list.Count;
        ResolveSliceBounds(length, ref startOpt, ref endOpt, step);
        int start = startOpt!.Value;
        int end = endOpt!.Value;

        var result = new List<object?>();

        if (step > 0)
        {
            if (start < 0) start += length;
            if (end < 0) end += length;

            start = Math.Max(0, Math.Min(start, length));
            end = Math.Min(length, end);

            for (int i = start; i < end; i += step)
            {
                result.Add(list[i]);
            }
        }
        else
        {
            if (start < -1) start += length;
            if (end < -1) end += length;

            if (start >= length) start = length - 1;
            if (start < -1) start = -1;
            if (end >= length) end = length - 1;

            for (int i = start; i > end; i += step)
            {
                result.Add(list[i]);
            }
        }

        return result;
    }

    /// <summary>
    /// 对字符串执行切片操作
    /// </summary>

    private string SliceString(string str, int? startOpt, int? endOpt, int step)
    {
        var length = str.Length;
        ResolveSliceBounds(length, ref startOpt, ref endOpt, step);
        int start = startOpt!.Value;
        int end = endOpt!.Value;

        var result = new System.Text.StringBuilder();

        if (step > 0)
        {
            if (start < 0) start += length;
            if (end < 0) end += length;

            start = Math.Max(0, Math.Min(start, length));
            end = Math.Min(length, end);

            for (int i = start; i < end; i += step)
            {
                result.Append(str[i]);
            }
        }
        else
        {
            if (start < -1) start += length;
            if (end < -1) end += length;

            if (start >= length) start = length - 1;
            if (start < -1) start = -1;
            if (end >= length) end = length - 1;

            for (int i = start; i > end; i += step)
            {
                result.Append(str[i]);
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// 重新排列参数以匹配函数参数定义(支持命名参数)
    /// </summary>
    /// <param name="function">函数元数据</param>
    /// <param name="positionalArgs">位置参数</param>
    /// <param name="namedArgNames">命名参数名称数组</param>
    /// <param name="namedArgValues">命名参数值数组</param>
    /// <returns>按函数参数定义顺序排列的参数数组</returns>

}
