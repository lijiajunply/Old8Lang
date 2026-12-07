using Old8Lang.AST.Expression;
using Old8Lang.Error;

namespace Old8Lang.Runtime;

/// <summary>
/// 全局函数 Where/Select/SelectMany/Take/Skip/ToList/Any/Fold/ForEach 的共享迭代核心。
/// 统一以「来源工厂」为输入：创建阶段不触碰来源，枚举阶段才获取遍历器，
/// foreach 负责在 break、异常与正常结束时释放上游。
/// </summary>
public static class LazySequenceOperations
{
    internal static IEnumerable<T> Filter<T>(Func<IEnumerable<T>> source, Func<T, bool> predicate)
    {
        foreach (var item in source())
        {
            if (predicate(item))
            {
                yield return item;
            }
        }
    }

    internal static IEnumerable<TResult> Project<T, TResult>(Func<IEnumerable<T>> source, Func<T, TResult> selector)
    {
        foreach (var item in source())
        {
            yield return selector(item);
        }
    }

    internal static IEnumerable<TResult> Flatten<T, TResult>(
        Func<IEnumerable<T>> source,
        Func<T, IEnumerable<TResult>> selector)
    {
        foreach (var item in source())
        {
            foreach (var inner in selector(item))
            {
                yield return inner;
            }
        }
    }

    internal static IEnumerable<T> Take<T>(Func<IEnumerable<T>> source, int count)
    {
        // Take(0) 直接结束：不获取上游遍历器，满足"零次触碰"契约。
        if (count <= 0)
        {
            yield break;
        }

        var taken = 0;
        foreach (var item in source())
        {
            yield return item;
            if (++taken >= count)
            {
                yield break;
            }
        }
    }

    internal static IEnumerable<T> Skip<T>(Func<IEnumerable<T>> source, int count)
    {
        var skipped = 0;
        foreach (var item in source())
        {
            if (skipped++ < count)
            {
                continue;
            }

            yield return item;
        }
    }

    internal static List<T> ToList<T>(Func<IEnumerable<T>> source)
    {
        var result = new List<T>();
        foreach (var item in source())
        {
            result.Add(item);
        }

        return result;
    }

    internal static bool Any<T>(Func<IEnumerable<T>> source, Func<T, bool>? predicate)
    {
        foreach (var item in source())
        {
            if (predicate is null || predicate(item))
            {
                return true;
            }
        }

        return false;
    }

    internal static T Fold<T>(Func<IEnumerable<T>> source, Func<T, T, T> folder, SourcePosition position)
    {
        using var enumerator = source().GetEnumerator();
        if (!enumerator.MoveNext())
        {
            throw new InvalidOperationError(position, "无法对空序列进行聚合操作");
        }

        var accumulator = enumerator.Current;
        while (enumerator.MoveNext())
        {
            accumulator = folder(accumulator, enumerator.Current);
        }

        return accumulator;
    }

    internal static void ForEach<T>(Func<IEnumerable<T>> source, Action<T> action)
    {
        foreach (var item in source())
        {
            action(item);
        }
    }
}
