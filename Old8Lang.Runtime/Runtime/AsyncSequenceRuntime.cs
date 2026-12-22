using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Runtime;

/// <summary>
/// 异步序列来源：每次枚举建立一个独立的运行会话。
/// </summary>
public interface IAsyncSequenceProvider
{
    IAsyncEnumerable<object?> EnumerateAsync(CancellationToken cancellationToken);
}

/// <summary>
/// 异步数据流的共享驱动（三端共用）。
/// 同步来源在遍历时按需适配为异步枚举，并发阶段只在这里建立有界会话；
/// 各后端只负责提供自己的来源枚举、回调调用与同步消费桥接。
/// </summary>
public static class AsyncSequenceRuntime
{
    /// <summary>
    /// 枚举任意来源：异步序列直接按会话枚举，同步来源经适配器逐项读取。
    /// </summary>
    public static async IAsyncEnumerable<object?> EnumerateSourceAsync(
        object? source,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (source is IAsyncSequenceProvider provider)
        {
            await foreach (var item in provider.EnumerateAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }

            yield break;
        }

        if (source is IAsyncEnumerable<object?> objectEnumerable)
        {
            var guarded = source is IlAsyncGeneratorStream
                ? LazySequenceRuntime.GuardSingleShotAsync(
                    source, () => objectEnumerable)
                : objectEnumerable;
            await foreach (var item in guarded
                             .WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }

            yield break;
        }

        if (source is IAsyncEnumerable<LangValueType> typedEnumerable)
        {
            await foreach (var item in typedEnumerable
                             .WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return item;
            }

            yield break;
        }

        var syncSource = sourceEnumerator?.Invoke(source)
                         ?? NativeLazySequenceRuntime.EnumerateSource(source);
        foreach (var item in syncSource)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return item;
        }
    }

    /// <summary>
    /// 并发投影：活动回调不超过 concurrency，已接收未交付元素共享 capacity 个许可。
    /// </summary>
    public static Func<CancellationToken, IAsyncEnumerable<object?>> ParallelMap(
        Func<CancellationToken, IAsyncEnumerable<object?>> sourceFactory,
        Func<object?, CancellationToken, Task<object?>> callback,
        int concurrency,
        int capacity,
        bool ordered)
    {
        if (concurrency <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(concurrency), "concurrency 必须大于 0");
        }

        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "capacity 必须大于 0");
        }

        return token => ParallelMapIterator(sourceFactory, callback, concurrency, capacity, ordered, token);
    }

    /// <summary>有界缓冲阶段：自己创建队列，容量满时停止读取上游。</summary>
    public static Func<CancellationToken, IAsyncEnumerable<object?>> Buffer(
        Func<CancellationToken, IAsyncEnumerable<object?>> sourceFactory,
        int capacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "capacity 必须大于 0");
        }

        return token => BufferIterator(sourceFactory, capacity, token);
    }

    /// <summary>把外部取消令牌链接到整条流水线。</summary>
    public static Func<CancellationToken, IAsyncEnumerable<object?>> WithCancellation(
        Func<CancellationToken, IAsyncEnumerable<object?>> sourceFactory,
        CancellationToken externalToken)
    {
        return token => WithCancellationIterator(sourceFactory, externalToken, token);
    }

    /// <summary>立即消费异步序列为列表。</summary>
    public static async Task<List<object?>> ToListAsync(
        Func<CancellationToken, IAsyncEnumerable<object?>> sourceFactory,
        CancellationToken cancellationToken = default)
    {
        var result = new List<object?>();
        await foreach (var item in sourceFactory(cancellationToken)
                           .WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            result.Add(item);
        }

        return result;
    }

    /// <summary>按顺序逐个等待异步动作。</summary>
    public static async Task<object?> ForEachAsync(
        Func<CancellationToken, IAsyncEnumerable<object?>> sourceFactory,
        Func<object?, CancellationToken, Task<object?>> action,
        CancellationToken cancellationToken = default)
    {
        await foreach (var item in sourceFactory(cancellationToken)
                           .WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            await action(item, cancellationToken).ConfigureAwait(false);
        }

        return VoidLangValue.Instance;
    }

    private static async IAsyncEnumerable<object?> ParallelMapIterator(
        Func<CancellationToken, IAsyncEnumerable<object?>> sourceFactory,
        Func<object?, CancellationToken, Task<object?>> callback,
        int concurrency,
        int capacity,
        bool ordered,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var sessionToken = sessionCts.Token;
        using var capacityGate = new SemaphoreSlim(capacity, capacity);
        using var concurrencyGate = new SemaphoreSlim(concurrency, concurrency);
        using var wake = new SemaphoreSlim(0, int.MaxValue);
        var state = new ParallelMapState(ordered);
        var source = sourceFactory(sessionToken).GetAsyncEnumerator(sessionToken);

        var pump = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                    await capacityGate.WaitAsync(sessionToken).ConfigureAwait(false);
                    bool hasNext;
                    try
                    {
                        hasNext = await source.MoveNextAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                        capacityGate.Release();
                        throw;
                    }

                    if (!hasNext)
                    {
                        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                        capacityGate.Release();
                        break;
                    }

                    // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                    if (sessionCts.IsCancellationRequested)
                    {
                        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                        capacityGate.Release();
                        break;
                    }

                    var item = source.Current;
                    // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                    await concurrencyGate.WaitAsync(sessionToken).ConfigureAwait(false);

                    Task<object?> pending;
                    try
                    {
                        pending = callback(item, sessionToken);
                    }
                    catch
                    {
                        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                        concurrencyGate.Release();
                        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                        capacityGate.Release();
                        throw;
                    }

                    // 回调生命周期由 state 的计数管理，不保留任何按元素增长的 Task 集合
                    var index = state.Register();
                    // ReSharper disable AccessToDisposedClosure // 外层层级 await 保证这些 using 资源在回调任务结束后才释放
                    _ = RunCallbackAsync(
                        pending, index, state, sessionCts, concurrencyGate, wake, sessionToken);
                    // ReSharper restore AccessToDisposedClosure
                }
            }
            // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
            catch (OperationCanceledException) when (sessionCts.IsCancellationRequested)
            {
                // 故障或外部取消：首个故障已记录，取消本身不再上报。
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // ReSharper disable AccessToDisposedClosure // 故障记录仅在当前迭代器释放资源前执行
                state.SetFault(ex, sessionCts, wake);
                // ReSharper restore AccessToDisposedClosure
            }
            finally
            {
                try
                {
                    await source.DisposeAsync().ConfigureAwait(false);
                }
                // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                catch (OperationCanceledException) when (sessionCts.IsCancellationRequested)
                {
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    state.SetCleanupError(ex);
                }

                state.MarkProducerDone();
                // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                wake.Release();
            }
        }, CancellationToken.None);

        var nextIndex = 0L;
        var cleanupErrorPropagated = false;
        try
        {
            while (true)
            {
                if (state.Fault is { } fault)
                {
                    ExceptionDispatchInfo.Capture(fault).Throw();
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException(cancellationToken);
                }

                object? value;
                bool hasValue;
                bool hasOutstanding;
                bool producerDone;
                lock (state.Gate)
                {
                    hasValue = state.TryTakeNext(ordered, ref nextIndex, out value);
                    hasOutstanding = state.HasOutstanding;
                    producerDone = state.ProducerDone;
                }

                if (hasValue)
                {
                    yield return value;
                    capacityGate.Release();
                    continue;
                }

                if (producerDone && !hasOutstanding)
                {
                    if (state.CleanupError is { } cleanupError)
                    {
                        cleanupErrorPropagated = true;
                        ExceptionDispatchInfo.Capture(cleanupError).Throw();
                    }

                    yield break;
                }

                try
                {
                    await wake.WaitAsync(sessionToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (sessionToken.IsCancellationRequested)
                {
                    if (state.Fault is { } pendingFault)
                    {
                        ExceptionDispatchInfo.Capture(pendingFault).Throw();
                    }

                    if (cancellationToken.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(cancellationToken);
                    }

                    throw;
                }
            }
        }
        finally
        {
            try
            {
                sessionCts.Cancel();
            }
            catch (ObjectDisposedException caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }

            try
            {
                await pump.ConfigureAwait(false);
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // 故障已由 state 记录；此处只等待清理结束。
            }

            // pump 结束后不会再有新回调；等待已注册回调全部释放信号量后再退出
            await state.WaitForCallbacksDrainedAsync().ConfigureAwait(false);

            // 消费者提前退出（无故障、非外部取消）时，清理异常按设计向外传播；
            // 已有原故障或外部取消时不覆盖原异常。
            if (!cleanupErrorPropagated && state.Fault is null && !cancellationToken.IsCancellationRequested &&
                state.CleanupError is { } lateCleanupError)
            {
                ExceptionDispatchInfo.Capture(lateCleanupError).Throw();
            }
        }
    }

    private static async Task RunCallbackAsync(
        Task<object?> pending,
        long index,
        ParallelMapState state,
        CancellationTokenSource sessionCts,
        SemaphoreSlim concurrencyGate,
        SemaphoreSlim wake,
        CancellationToken sessionToken)
    {
        try
        {
            var result = await pending.ConfigureAwait(false);
            state.Store(index, result, wake);
        }
        catch (OperationCanceledException) when (sessionToken.IsCancellationRequested)
        {
            state.CompleteWithoutResult(wake);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            state.SetFault(ex, sessionCts, wake);
        }
        finally
        {
            concurrencyGate.Release();
            state.CallbackFinished();
        }
    }

    private static async IAsyncEnumerable<object?> BufferIterator(
        Func<CancellationToken, IAsyncEnumerable<object?>> sourceFactory,
        int capacity,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var channel = Channel.CreateBounded<object?>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });

        var producer = Task.Run(async () =>
        {
            try
            {
                // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                await foreach (var item in sourceFactory(sessionCts.Token)
                                   // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                                   .WithCancellation(sessionCts.Token).ConfigureAwait(false))
                {
                    // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                    await channel.Writer.WriteAsync(item, sessionCts.Token).ConfigureAwait(false);
                }

                channel.Writer.TryComplete();
            }
            // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
            catch (OperationCanceledException) when (sessionCts.IsCancellationRequested)
            {
                channel.Writer.TryComplete();
            }
            catch (Exception ex) when (ex is Old8Exception or ObjectDisposedException or AggregateException or InvalidOperationException or IOException or System.Net.Sockets.SocketException or OperationCanceledException) {
                channel.Writer.TryComplete(ex);
            }
        }, CancellationToken.None);

        try
        {
            while (true)
            {
                bool hasMore;
                try
                {
                    hasMore = await channel.Reader.WaitToReadAsync(sessionCts.Token).ConfigureAwait(false);
                }
                catch (ChannelClosedException ex) when (ex.InnerException is not null)
                {
                    // 上游故障以原异常暴露，避免 ChannelClosedException 覆盖诊断。
                    ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    throw;
                }

                if (!hasMore)
                {
                    break;
                }

                while (channel.Reader.TryRead(out var item))
                {
                    yield return item;
                }
            }
        }
        finally
        {
            try
            {
                sessionCts.Cancel();
            }
            catch (ObjectDisposedException caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }

            channel.Writer.TryComplete();
            try
            {
                await producer.ConfigureAwait(false);
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // 生产者故障已经通过 channel 完成；消费者退出时的清理不再覆盖。
            }
        }
    }

    private static async IAsyncEnumerable<object?> WithCancellationIterator(
        Func<CancellationToken, IAsyncEnumerable<object?>> sourceFactory,
        CancellationToken externalToken,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(externalToken, cancellationToken);
        await foreach (var item in sourceFactory(linked.Token)
                           .WithCancellation(linked.Token).ConfigureAwait(false))
        {
            yield return item;
        }
    }

    private sealed class ParallelMapState(bool ordered)
    {
        public readonly object Gate = new();
        private readonly Dictionary<long, object?> _orderedValues = new();
        private readonly Queue<object?> _unorderedValues = new();
        private long _nextIndex;
        private int _outstanding;
        private int _buffered;
        private int _activeCallbacks;
        private TaskCompletionSource? _drainTcs;

        public Exception? Fault { get; private set; }
        public Exception? CleanupError { get; private set; }
        public bool ProducerDone { get; private set; }

        public bool HasOutstanding
        {
            get { return _outstanding > 0 || _buffered > 0; }
        }

        public long Register()
        {
            lock (Gate)
            {
                _outstanding++;
                _activeCallbacks++;
                return _nextIndex++;
            }
        }

        /// <summary>回调体全部结束（含信号量释放）后调用，计数归零时唤醒排空等待者。</summary>
        public void CallbackFinished()
        {
            TaskCompletionSource? drain = null;
            lock (Gate)
            {
                if (--_activeCallbacks == 0)
                {
                    drain = _drainTcs;
                    _drainTcs = null;
                }
            }

            drain?.TrySetResult();
        }

        /// <summary>等待所有已注册回调结束；须在生产者停止启动新回调后调用。</summary>
        public Task WaitForCallbacksDrainedAsync()
        {
            lock (Gate)
            {
                if (_activeCallbacks == 0)
                {
                    return Task.CompletedTask;
                }

                _drainTcs ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return _drainTcs.Task;
            }
        }

        public void Store(long index, object? value, SemaphoreSlim wake)
        {
            lock (Gate)
            {
                if (ordered)
                {
                    _orderedValues[index] = value;
                }
                else
                {
                    _unorderedValues.Enqueue(value);
                }

                _buffered++;
                _outstanding--;
            }

            wake.Release();
        }

        public void CompleteWithoutResult(SemaphoreSlim wake)
        {
            lock (Gate)
            {
                _outstanding--;
            }

            wake.Release();
        }

        public bool TryTakeNext(bool useOrdered, ref long nextIndex, out object? value)
        {
            if (useOrdered)
            {
                if (_orderedValues.TryGetValue(nextIndex, out value))
                {
                    _orderedValues.Remove(nextIndex);
                    nextIndex++;
                    _buffered--;
                    return true;
                }

                value = null;
                return false;
            }

            if (_unorderedValues.Count > 0)
            {
                value = _unorderedValues.Dequeue();
                _buffered--;
                return true;
            }

            value = null;
            return false;
        }

        public void SetFault(Exception exception, CancellationTokenSource sessionCts, SemaphoreSlim wake)
        {
            var recorded = false;
            lock (Gate)
            {
                if (Fault is null)
                {
                    Fault = exception;
                    recorded = true;
                }
            }

            if (!recorded)
            {
                return;
            }

            try
            {
                sessionCts.Cancel();
            }
            catch (ObjectDisposedException caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }

            wake.Release();
        }

        public void SetCleanupError(Exception exception)
        {
            lock (Gate)
            {
                CleanupError ??= exception;
            }
        }

        public void MarkProducerDone()
        {
            lock (Gate)
            {
                ProducerDone = true;
            }
        }
    }

    /// <summary>
    /// 原生值后端的默认异步回调契约：回调必须是可调用值且返回任务。
    /// </summary>
    public static async Task<object?> InvokeCallbackAsync(
        object? callable,
        object? argument,
        CancellationToken cancellationToken)
    {
        object? result;
        if (callable is Delegate)
        {
            result = LazySequenceCallbacks.Invoke(callable, [argument]);
        }
        else if (callable is FuncLangValue function)
        {
            // 没有宿主上下文时显式使用空目录，避免隐式继承进程默认模块目录。
            result = function.Run(
                new VariateManager { StandardLibraries = StandardLibraryCatalog.Empty },
                [LangValueType.ObjToValue(argument)]);
        }
        else
        {
            throw new TypeError(new SourcePosition(),
                $"类型不匹配: 异步数据流的回调必须是函数，但得到 {callable?.GetType().Name ?? "null"}");
        }

        _ = cancellationToken;
        var task = IlRuntimeFunctions.ToAwaitableTask(result);
        return await task.ConfigureAwait(false);
    }
}
