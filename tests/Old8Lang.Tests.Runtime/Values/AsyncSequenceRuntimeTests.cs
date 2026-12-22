using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Old8Lang.Runtime;

namespace Old8Lang.Tests.Runtime.Values;

/// <summary>
/// P5 异步有界数据流的核心契约测试：并发上限、容量预算、排序、故障优先、
/// 取消、清理与外部 Channel 所有权。关键等待用 TCS/信号控制，另有 100–150ms
/// 粗粒度窗口与 5s 超时用于确认「没有额外工作启动」，属关键场景粗阈值用例。
/// </summary>
[Trait("Category", "PerformanceSmoke")]
public class AsyncSequenceRuntimeTests
{
    private static async IAsyncEnumerable<object?> ItemsAsync(
        int count,
        Action<int>? onPull = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        for (var i = 1; i <= count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            onPull?.Invoke(i);
            yield return i;
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.ElapsedMilliseconds > timeoutMs)
            {
                throw new TimeoutException("等待条件超时");
            }

            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task ParallelMap_ConcurrencyGate_LimitsActiveCallbacks()
    {
        const int concurrency = 3;
        const int total = 12;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        var active = 0;
        var maxActive = 0;

        var factory = AsyncSequenceRuntime.ParallelMap(
            _ => ItemsAsync(total),
            async (item, token) =>
            {
                var current = Interlocked.Increment(ref active);
                // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                InterlockedMax(ref maxActive, current);
                // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                Interlocked.Increment(ref started);
                await gate.Task.WaitAsync(token).ConfigureAwait(false);
                Interlocked.Decrement(ref active);
                return item;
            },
            concurrency,
            capacity: 8,
            ordered: true);

        var consume = AsyncSequenceRuntime.ToListAsync(factory);
        await WaitUntilAsync(() => Volatile.Read(ref started) >= concurrency);
        await Task.Delay(100);
        Assert.Equal(concurrency, Volatile.Read(ref started));

        gate.SetResult();
        var result = await consume;
        Assert.Equal(total, result.Count);
        Assert.Equal(Enumerable.Range(1, total).Select(i => (object?)i), result);
        Assert.True(Volatile.Read(ref maxActive) <= concurrency);
    }

    [Fact]
    public async Task ParallelMap_Ordered_WaitsForEarlierIndex()
    {
        const int total = 3;
        var gates = Enumerable.Range(0, total)
            .Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))
            .ToArray();
        var started = 0;

        var factory = AsyncSequenceRuntime.ParallelMap(
            _ => ItemsAsync(total),
            async (item, token) =>
            {
                Interlocked.Increment(ref started);
                await gates[(int)item! - 1].Task.WaitAsync(token).ConfigureAwait(false);
                return item;
            },
            concurrency: total,
            capacity: total,
            ordered: true);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var enumerator = factory(timeout.Token).GetAsyncEnumerator(timeout.Token);
        try
        {
            var move = enumerator.MoveNextAsync();
            await WaitUntilAsync(() => Volatile.Read(ref started) == total);

            gates[2].SetResult();
            await Task.Delay(100);
            Assert.False(move.IsCompleted);

            gates[0].SetResult();
            Assert.True(await move);
            Assert.Equal(1, enumerator.Current);
        }
        finally
        {
            await enumerator.DisposeAsync();
        }
    }

    [Fact]
    public async Task ParallelMap_Unordered_DeliversCompletedFirst()
    {
        const int total = 3;
        var gates = Enumerable.Range(0, total)
            .Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))
            .ToArray();
        var started = 0;

        var factory = AsyncSequenceRuntime.ParallelMap(
            _ => ItemsAsync(total),
            async (item, token) =>
            {
                Interlocked.Increment(ref started);
                await gates[(int)item! - 1].Task.WaitAsync(token).ConfigureAwait(false);
                return item;
            },
            concurrency: total,
            capacity: total,
            ordered: false);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var enumerator = factory(timeout.Token).GetAsyncEnumerator(timeout.Token);
        try
        {
            var move = enumerator.MoveNextAsync();
            await WaitUntilAsync(() => Volatile.Read(ref started) == total);

            gates[2].SetResult();
            Assert.True(await move.AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(3, enumerator.Current);
        }
        finally
        {
            await enumerator.DisposeAsync();
        }
    }

    [Fact]
    public async Task ParallelMap_CapacityOne_BoundsPullAheadWhileConsumerIdle()
    {
        var pulled = 0;
        var factory = AsyncSequenceRuntime.ParallelMap(
            // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
            _ => ItemsAsync(50, _ => Interlocked.Increment(ref pulled)),
            (item, _) => Task.FromResult(item),
            concurrency: 4,
            capacity: 1,
            ordered: true);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var enumerator = factory(timeout.Token).GetAsyncEnumerator(timeout.Token);
        try
        {
            Assert.True(await enumerator.MoveNextAsync());
            Assert.Equal(1, enumerator.Current);
            await Task.Delay(150);
            Assert.Equal(1, Volatile.Read(ref pulled));

            Assert.True(await enumerator.MoveNextAsync());
            Assert.Equal(2, enumerator.Current);
            await Task.Delay(150);
            Assert.Equal(2, Volatile.Read(ref pulled));
        }
        finally
        {
            await enumerator.DisposeAsync();
        }
    }

    [Fact]
    public async Task ParallelMap_FirstFault_CancelsStartedWorkAndWins()
    {
        var fault = new InvalidOperationException("callback-boom");
        var started = 0;
        var cancelled = 0;

        var factory = AsyncSequenceRuntime.ParallelMap(
            _ => ItemsAsync(10),
            async (item, token) =>
            {
                Interlocked.Increment(ref started);
                if ((int)item! == 2)
                {
                    await Task.Delay(20, CancellationToken.None).ConfigureAwait(false);
                    throw fault;
                }

                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                    Interlocked.Increment(ref cancelled);
                    throw;
                }

                return item;
            },
            concurrency: 3,
            capacity: 3,
            ordered: true);

        var consume = AsyncSequenceRuntime.ToListAsync(factory);
        await WaitUntilAsync(() => Volatile.Read(ref started) == 3);
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => consume);

        Assert.Same(fault, thrown);
        Assert.Equal(2, Volatile.Read(ref cancelled));
    }

    [Fact]
    public async Task ParallelMap_ExternalCancellation_ReportsCancellation()
    {
        using var cts = new CancellationTokenSource();
        var started = 0;
        var cancelled = 0;

        var factory = AsyncSequenceRuntime.ParallelMap(
            _ => ItemsAsync(10),
            async (item, token) =>
            {
                Interlocked.Increment(ref started);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                    Interlocked.Increment(ref cancelled);
                    throw;
                }

                return item;
            },
            concurrency: 2,
            capacity: 2,
            ordered: true);

        var consume = AsyncSequenceRuntime.ToListAsync(factory, cts.Token);
        await WaitUntilAsync(() => Volatile.Read(ref started) >= 1);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => consume);
        Assert.True(Volatile.Read(ref cancelled) >= 1);
    }

    [Fact]
    public async Task ParallelMap_FaultWinsOverLaterExternalCancellation()
    {
        using var cts = new CancellationTokenSource();
        var fault = new InvalidOperationException("fault-first");
        var faultSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var factory = AsyncSequenceRuntime.ParallelMap(
            _ => ItemsAsync(10),
            async (item, token) =>
            {
                if ((int)item! == 1)
                {
                    await Task.Delay(10, CancellationToken.None).ConfigureAwait(false);
                    faultSignal.TrySetResult();
                    throw fault;
                }

                await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                return item;
            },
            concurrency: 2,
            capacity: 2,
            ordered: true);

        var consume = AsyncSequenceRuntime.ToListAsync(factory, cts.Token);
        await faultSignal.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(50);
        cts.Cancel();

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => consume);
        Assert.Same(fault, thrown);
    }

    [Fact]
    public async Task ParallelMap_DisposeAfterBreak_CancelsInFlightAndDisposesSource()
    {
        var pulled = 0;
        var disposed = 0;
        var callbackCancelled = 0;

        async IAsyncEnumerable<object?> SourceWithDispose(
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            try
            {
                for (var i = 1; i <= 50; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                    Interlocked.Increment(ref pulled);
                    yield return i;
                }
            }
            finally
            {
                // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                Interlocked.Increment(ref disposed);
            }
        }

        var factory = AsyncSequenceRuntime.ParallelMap(
            token => SourceWithDispose(token),
            async (item, token) =>
            {
                if ((int)item! == 1)
                {
                    return item;
                }

                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                    Interlocked.Increment(ref callbackCancelled);
                    throw;
                }

                return item;
            },
            concurrency: 2,
            capacity: 2,
            ordered: true);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var enumerator = factory(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal(1, enumerator.Current);
        await Task.Delay(100);
        Assert.Equal(2, Volatile.Read(ref pulled));

        await enumerator.DisposeAsync();

        Assert.Equal(1, Volatile.Read(ref disposed));
        Assert.Equal(1, Volatile.Read(ref callbackCancelled));
    }

    [Fact]
    public async Task ParallelMap_CleanupError_DoesNotOverrideOriginalFault()
    {
        var cleanupError = new InvalidOperationException("dispose-boom");
        var fault = new ApplicationException("callback-boom");

        var factory = AsyncSequenceRuntime.ParallelMap(
            _ => new ThrowOnDisposeEnumerable(5, cleanupError),
            (item, _) => (int)item! == 2
                ? Task.FromException<object?>(fault)
                : Task.FromResult<object?>(item),
            concurrency: 1,
            capacity: 1,
            ordered: true);

        var thrown = await Assert.ThrowsAsync<ApplicationException>(
            () => AsyncSequenceRuntime.ToListAsync(factory));
        Assert.Same(fault, thrown);
    }

    [Fact]
    public async Task ParallelMap_CleanupError_PropagatesWithoutOriginalFault()
    {
        var cleanupError = new InvalidOperationException("dispose-boom");

        var factory = AsyncSequenceRuntime.ParallelMap(
            _ => new ThrowOnDisposeEnumerable(3, cleanupError),
            (item, _) => Task.FromResult(item),
            concurrency: 1,
            capacity: 2,
            ordered: true);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AsyncSequenceRuntime.ToListAsync(factory));
        Assert.Same(cleanupError, thrown);
    }

    [Fact]
    public async Task ParallelMap_ConsumerBreak_CleanupErrorPropagatesWithoutOriginalFault()
    {
        var cleanupError = new InvalidOperationException("dispose-boom");

        var factory = AsyncSequenceRuntime.ParallelMap(
            _ => new ThrowOnDisposeEnumerable(5, cleanupError),
            (item, _) => Task.FromResult(item),
            concurrency: 1,
            capacity: 1,
            ordered: true);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var enumerator = factory(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal(1, enumerator.Current);

        // 消费者中途退出（无原故障）：上游清理异常必须向外传播，不得静默吞掉
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await enumerator.DisposeAsync());
        Assert.Same(cleanupError, thrown);
    }

    [Fact]
    public async Task ParallelMap_LongStream_DoesNotRetainPerElementTasks()
    {
        const int total = 2_000_000;
        var factory = AsyncSequenceRuntime.ParallelMap(
            _ => ItemsAsync(total),
            (item, _) => Task.FromResult(item),
            concurrency: 4,
            capacity: 4,
            ordered: true);

        // 预热：让 JIT 与对象池在基线前稳定
        var warmup = AsyncSequenceRuntime.ParallelMap(
            _ => ItemsAsync(2_000),
            (item, _) => Task.FromResult(item),
            concurrency: 4,
            capacity: 4,
            ordered: true);
        await AsyncSequenceRuntime.ToListAsync(warmup);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var baseline = GC.GetTotalMemory(true);

        long during = 0;
        var count = 0;
        await foreach (var item in factory(CancellationToken.None))
        {
            count++;
            if (count == total - 1_000)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                during = GC.GetTotalMemory(true);
            }

            _ = item;
        }

        Assert.Equal(total, count);
        var retained = during - baseline;
        // 旧实现按元素保留历史回调 Task（200 万 × 上百字节，约 160MB 以上）；
        // 有界实现中途实测在 1MB 量级，阈值取 16MB 只拦截随元素数线性增长的退化。
        Assert.True(retained < 16 * 1024 * 1024,
            $"长流中途额外占用 {retained / 1024.0 / 1024.0:F2} MB，超出有界上限");
    }

    [Fact]
    public async Task Buffer_BoundsProducerAheadAndDisposesSource()
    {
        const int capacity = 3;
        var pulled = 0;
        var disposed = 0;

        async IAsyncEnumerable<object?> SourceWithDispose(
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            try
            {
                for (var i = 1; i <= 50; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                    Interlocked.Increment(ref pulled);
                    yield return i;
                }
            }
            finally
            {
                // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                Interlocked.Increment(ref disposed);
            }
        }

        var factory = AsyncSequenceRuntime.Buffer(token => SourceWithDispose(token), capacity);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var enumerator = factory(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await enumerator.MoveNextAsync());
        await Task.Delay(150);
        // 通道满载 capacity 项，生产者再持有至多一项等待写入。
        Assert.InRange(Volatile.Read(ref pulled), 1, capacity + 2);

        await enumerator.DisposeAsync();
        Assert.Equal(1, Volatile.Read(ref disposed));
    }

    [Fact]
    public async Task Buffer_UpstreamFault_RethrowsOriginalError()
    {
        var fault = new InvalidOperationException("source-boom");

        async IAsyncEnumerable<object?> Faulting(
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            _ = cancellationToken;
            yield return 1;
            yield return 2;
            await Task.Yield();
            throw fault;
        }

        var factory = AsyncSequenceRuntime.Buffer(token => Faulting(token), capacity: 2);
        var enumerator = factory(CancellationToken.None).GetAsyncEnumerator();
        try
        {
            Assert.True(await enumerator.MoveNextAsync());
            Assert.True(await enumerator.MoveNextAsync());
            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
                async () => await enumerator.MoveNextAsync());
            Assert.Same(fault, thrown);
        }
        finally
        {
            await enumerator.DisposeAsync();
        }
    }

    [Fact]
    public async Task ExternalProvider_NotClosedByPipeline()
    {
        var channel = Channel.CreateUnbounded<int>();
        await channel.Writer.WriteAsync(1);
        await channel.Writer.WriteAsync(2);
        var provider = new ProviderSource(token => ReadChannelAsync(channel, token));

        var factory = AsyncSequenceRuntime.ParallelMap(
            token => provider.EnumerateAsync(token),
            (item, _) => Task.FromResult(item),
            concurrency: 1,
            capacity: 2,
            ordered: true);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var enumerator = factory(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal(1, enumerator.Current);
        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal(2, enumerator.Current);
        await enumerator.DisposeAsync();

        // 外部 Channel 不应被流水线关闭，仍可写入并自行完成。
        Assert.True(channel.Writer.TryWrite(99));
        Assert.True(channel.Writer.TryComplete());
    }

    [Fact]
    public async Task MultiStage_BudgetsCompoundButStayBounded()
    {
        var pulled = 0;
        var stage1 = AsyncSequenceRuntime.ParallelMap(
            // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
            _ => ItemsAsync(500, _ => Interlocked.Increment(ref pulled)),
            (item, _) => Task.FromResult(item),
            concurrency: 2,
            capacity: 1,
            ordered: true);
        var stage2 = AsyncSequenceRuntime.Buffer(stage1, capacity: 2);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var enumerator = stage2(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await enumerator.MoveNextAsync());
        await Task.Delay(150);
        // 缓冲 2 + 生产者在写 1 + 消费方已取 1 + ParallelMap 已接收未交付 1。
        Assert.InRange(Volatile.Read(ref pulled), 1, 5);

        await enumerator.DisposeAsync();
    }

    private static async IAsyncEnumerable<object?> ReadChannelAsync(
        Channel<int> channel,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return item;
        }
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int snapshot;
        do
        {
            snapshot = Volatile.Read(ref target);
            if (value <= snapshot)
            {
                return;
            }
        } while (Interlocked.CompareExchange(ref target, value, snapshot) != snapshot);
    }

    private sealed class ProviderSource(Func<CancellationToken, IAsyncEnumerable<object?>> enumerate)
        : IAsyncSequenceProvider
    {
        public IAsyncEnumerable<object?> EnumerateAsync(CancellationToken cancellationToken) =>
            enumerate(cancellationToken);
    }

    private sealed class ThrowOnDisposeEnumerable(int count, Exception disposeError) : IAsyncEnumerable<object?>
    {
        public IAsyncEnumerator<object?> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            new Enumerator(count, disposeError);

        private sealed class Enumerator(int count, Exception disposeError) : IAsyncEnumerator<object?>
        {
            private int _index;

            public object? Current { get; private set; }

            public ValueTask<bool> MoveNextAsync()
            {
                if (_index >= count)
                {
                    return ValueTask.FromResult(false);
                }

                _index++;
                Current = _index;
                return ValueTask.FromResult(true);
            }

            public ValueTask DisposeAsync() => ValueTask.FromException(disposeError);
        }
    }
}
