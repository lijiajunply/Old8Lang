namespace Old8Lang.Runtime;

/// <summary>惰性序列 Random/Shuffle 的随机索引源，测试可注入受控来源。</summary>
public static class LazySequenceRandom
{
    private static readonly AsyncLocal<Func<int, int>?> TestNextIndex = new();

    public sealed class Scope(Func<int, int>? previous) : IDisposable
    {
        public void Dispose() => TestNextIndex.Value = previous;
    }

    public static IDisposable UseControlledSource(Func<int, int> nextIndex)
    {
        var previous = TestNextIndex.Value;
        TestNextIndex.Value = nextIndex ?? throw new ArgumentNullException(nameof(nextIndex));
        return new Scope(previous);
    }

    public static int NextIndex(int exclusiveUpper)
    {
        if (exclusiveUpper <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(exclusiveUpper));
        }

        var hook = TestNextIndex.Value;
        if (hook is null)
        {
            return Random.Shared.Next(exclusiveUpper);
        }

        var index = hook(exclusiveUpper);
        if (index < 0 || index >= exclusiveUpper)
        {
            throw new InvalidOperationException(
                $"受控随机源返回了越界索引 {index}（范围 0..{exclusiveUpper - 1}）");
        }

        return index;
    }
}
