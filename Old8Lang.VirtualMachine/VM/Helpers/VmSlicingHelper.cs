using System.Collections;
using System.Text;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 虚拟机切片操作无状态辅助类（数组、列表、字符串）。
/// </summary>
internal static class VmSlicingHelper
{
    public static object SliceArray(Array array, int? startOpt, int? endOpt, int step)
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

    public static object SliceList(IList list, int? startOpt, int? endOpt, int step)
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

    public static string SliceString(string str, int? startOpt, int? endOpt, int step)
    {
        var length = str.Length;
        ResolveSliceBounds(length, ref startOpt, ref endOpt, step);
        int start = startOpt!.Value;
        int end = endOpt!.Value;

        var result = new StringBuilder();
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

    private static void ResolveSliceBounds(int length, ref int? start, ref int? end, int step)
    {
        start ??= step > 0 ? 0 : length - 1;
        end ??= step > 0 ? length : -1;
    }
}
