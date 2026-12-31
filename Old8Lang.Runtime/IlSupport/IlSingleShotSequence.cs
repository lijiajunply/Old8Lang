using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译后端同步生成器的单次枚举包装：第一次 GetEnumerator 后即标记占用，
/// 再次枚举抛 INVALID_OPERATION_ERROR（与解释器/VM 的单次来源契约一致）。
/// </summary>
public sealed class IlSingleShotSequence(IEnumerable<object?> source, SourcePosition position = default)
    : IEnumerable<object?>
{
    private IEnumerable<object?>? _source = source;

    public IEnumerator<object?> GetEnumerator()
    {
        var current = Interlocked.Exchange(ref _source, null);
        if (current is null)
        {
            throw new InvalidOperationError(new SourcePosition(),
                "单次来源已被消费，不能再次遍历",
                "生成器、异步流等单次来源在同一对象上只允许取得一次遍历器");
        }

        return new GuardedEnumerator(current.GetEnumerator(), position);
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    private sealed class GuardedEnumerator(IEnumerator<object?> inner, SourcePosition position) : IEnumerator<object?>
    {
        public object? Current => inner.Current;
        object System.Collections.IEnumerator.Current => Current!;

        public bool MoveNext()
        {
            using var guard = IlRecursionGuard.Enter(position);
            return inner.MoveNext();
        }

        public void Reset() => inner.Reset();

        public void Dispose() => inner.Dispose();
    }
}
