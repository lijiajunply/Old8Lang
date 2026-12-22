using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.Error;
using Old8Lang.Runtime;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>Roslyn 转译后端 LINQ 查询的运行期原语：数据源检查、排序与分组。</summary>
public static class IlLinqIntrinsics
{
    public static IEnumerable<object?> EnumerateSource(object? source, SourcePosition position)
    {
        if (source is null or int or long or double or bool or char)
        {
            throw new InvalidOperationError(position, "LINQ 查询的数据源必须是可枚举集合");
        }

        try
        {
            return IlDynamicIntrinsics.Enumerate(source);
        }
        catch (TypeError)
        {
            throw new InvalidOperationError(position, "LINQ 查询的数据源必须是可枚举集合");
        }
    }

    public static List<Dictionary<string, object?>> OrderRows(
        List<Dictionary<string, object?>> rows,
        Func<Dictionary<string, object?>, object?[]> keySelector,
        bool[] ascending)
    {
        var keyed = new List<(Dictionary<string, object?> Row, object?[] Keys, int Index)>(rows.Count);
        for (var index = 0; index < rows.Count; index++)
        {
            keyed.Add((rows[index], keySelector(rows[index]), index));
        }

        keyed.Sort((left, right) =>
        {
            for (var keyIndex = 0; keyIndex < ascending.Length; keyIndex++)
            {
                var comparison = CompareKeys(left.Keys[keyIndex], right.Keys[keyIndex]);
                if (comparison != 0)
                {
                    return ascending[keyIndex] ? comparison : -comparison;
                }
            }

            return left.Index.CompareTo(right.Index);
        });
        return [.. keyed.Select(entry => entry.Row)];
    }

    public static List<object?> GroupRows(
        List<Dictionary<string, object?>> rows,
        Func<Dictionary<string, object?>, object?> keySelector,
        Func<Dictionary<string, object?>, object?> elementSelector)
    {
        var groups = new List<(object? Key, List<object?> Values)>();
        foreach (var row in rows)
        {
            var key = keySelector(row);
            var element = elementSelector(row);
            var found = groups.FindIndex(group => IlDynamicIntrinsics.Equal(group.Key, key));
            if (found < 0)
            {
                groups.Add((key, [element]));
            }
            else
            {
                groups[found].Values.Add(element);
            }
        }

        var result = new List<object?>(groups.Count);
        foreach (var (key, values) in groups)
        {
            result.Add(new Dictionary<object, object?>
            {
                ["Key"] = key,
                ["Values"] = values
            });
        }

        return result;
    }

    private static int CompareKeys(object? left, object? right)
    {
        if (left is null && right is null) return 0;
        if (left is null) return -1;
        if (right is null) return 1;
        if (left is int leftInt && right is int rightInt) return leftInt.CompareTo(rightInt);
        if (left is string leftText && right is string rightText)
            return string.CompareOrdinal(leftText, rightText);
        if (left is IComparable comparable)
        {
            try
            {
                return comparable.CompareTo(right);
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // 回退到字符串比较
            }
        }

        return string.CompareOrdinal(left.ToString(), right.ToString());
    }
}
