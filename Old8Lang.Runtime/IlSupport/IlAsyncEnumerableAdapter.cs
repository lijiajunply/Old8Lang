using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>把 C# 异步迭代器产出的 IAsyncEnumerable 包装为 Roslyn 后端的单次异步流值。</summary>
public sealed class IlAsyncEnumerableAdapter(IAsyncEnumerable<object?> source, SourcePosition position = default)
    : IAsyncEnumerable<object?>
{
    private IAsyncEnumerable<object?>? _source = source;

    public IAsyncEnumerator<object?> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        var current = Interlocked.Exchange(ref _source, null);
        if (current is null)
        {
            throw new InvalidOperationError(new SourcePosition(),
                "单次来源已被消费，不能再次遍历",
                "异步生成器、异步流等单次来源在同一对象上只允许取得一次遍历器");
        }

        return new GuardedAsyncEnumerator(current.GetAsyncEnumerator(cancellationToken), position);
    }

    private sealed class GuardedAsyncEnumerator(IAsyncEnumerator<object?> inner, SourcePosition position)
        : IAsyncEnumerator<object?>
    {
        public object? Current => inner.Current;

        public async ValueTask<bool> MoveNextAsync()
        {
            using var guard = IlRecursionGuard.EnterAsync(position);
            return await inner.MoveNextAsync();
        }

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
