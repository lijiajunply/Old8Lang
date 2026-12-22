using System.Collections;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Old8Lang.AsyncGeneration;
using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// IL 模式异步生成器的产出端：由生成器的异步状态机在 <c>yield</c> 处写入元素。
/// </summary>
public sealed class IlAsyncYieldEmitter
{
    private readonly Channel<object?> _channel = Channel.CreateUnbounded<object?>(
        new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = true,
            AllowSynchronousContinuations = false
        });

    private readonly CancellationToken _cancellationToken;
    private readonly bool _synchronousMode;
    private readonly Lock _sync = new();
    private TaskCompletionSource? _resumeTcs;
    private bool _cancelled;
    private bool _hasYielded;
    private object? _yieldedValue;

    internal IlAsyncYieldEmitter(CancellationToken cancellationToken, bool synchronousMode = false)
    {
        _cancellationToken = cancellationToken;
        _synchronousMode = synchronousMode;
    }

    internal ChannelReader<object?> Reader => _channel.Reader;

    internal bool IsCancellationRequested => _cancellationToken.IsCancellationRequested || _cancelled;

    /// <summary>生成器体（含 finally）的执行异常，供迭代器提前释放时抛给调用方。</summary>
    internal Exception? Failure { get; private set; }

    internal bool HasYielded => _hasYielded;

    internal object? YieldedValue => _yieldedValue;

    internal void ConsumeYielded()
    {
        _hasYielded = false;
        _yieldedValue = null;
    }

    /// <summary>
    /// 以非阻塞方式产出一个元素到异步流，并返回等待消费者推进下一次迭代的 <see cref="Task"/>。
    /// 若消费者已取消迭代则返回已取消任务，以便恢复后抛出 <see cref="OperationCanceledException"/> 触发生成器内的 <c>finally</c>。
    /// </summary>
    public Task YieldAsync(object? value)
    {
        if (_synchronousMode)
        {
            if (_cancelled || _cancellationToken.IsCancellationRequested)
            {
                return Task.FromException(new GeneratorAbortException());
            }

            _yieldedValue = value;
            _hasYielded = true;
            // 同步生成器不使用 RunContinuationsAsynchronously，使 Resume() 在调用线程同步推进状态机
            var syncTcs = new TaskCompletionSource();
            _resumeTcs = syncTcs;
            return syncTcs.Task;
        }

        TaskCompletionSource resumeTcs;
        lock (_sync)
        {
            if (_cancelled || _cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled(_cancellationToken.IsCancellationRequested
                    ? _cancellationToken
                    : new CancellationToken(canceled: true));
            }

            resumeTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _resumeTcs = resumeTcs;
        }

        _channel.Writer.TryWrite(value);
        return resumeTcs.Task;
    }

    /// <summary>
    /// 同步兼容入口：委托给 <see cref="YieldAsync"/>。状态机生成的 IL 统一调用非阻塞的 <see cref="YieldAsync"/>。
    /// </summary>
    public void Yield(object? value) => YieldAsync(value).GetAwaiter().GetResult();

    internal void Resume()
    {
        TaskCompletionSource? tcs;
        lock (_sync)
        {
            tcs = _resumeTcs;
            _resumeTcs = null;
        }

        tcs?.TrySetResult();
    }

    internal void Cancel()
    {
        TaskCompletionSource? tcs;
        lock (_sync)
        {
            _cancelled = true;
            tcs = _resumeTcs;
            _resumeTcs = null;
        }

        if (_synchronousMode)
            tcs?.TrySetException(new GeneratorAbortException());
        else
            tcs?.TrySetCanceled(_cancellationToken.IsCancellationRequested
                ? _cancellationToken
                : new CancellationToken(canceled: true));
    }

    internal void Complete() => _channel.Writer.TryComplete();

    internal void Fail(Exception exception)
    {
        Failure = exception;
        _channel.Writer.TryComplete(exception);
    }
}

/// <summary>
/// IL 模式异步生成器返回的 <see cref="IAsyncEnumerable{T}"/> 包装：
/// 延迟启动底层异步状态机，按序流出 <c>yield</c> 的元素并在对应位置重抛异常。
/// </summary>
public sealed class IlAsyncGeneratorStream(Func<IlAsyncYieldEmitter, Task<object?>> producerFactory)
    : IAsyncEnumerable<object?>
{
    public IAsyncEnumerator<object?> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        => new Enumerator(producerFactory, cancellationToken);

    private sealed class Enumerator : IAsyncEnumerator<object?>
    {
        private readonly Func<IlAsyncYieldEmitter, Task<object?>> _producerFactory;
        private readonly CancellationTokenSource _cts;
        private readonly IlAsyncYieldEmitter _emitter;
        private readonly CancellationTokenRegistration _cancelRegistration;
        private Task? _producerTask;
        private object? _current;
        private bool _disposed;
        private bool _hasCurrent;

        public Enumerator(Func<IlAsyncYieldEmitter, Task<object?>> producerFactory, CancellationToken cancellationToken)
        {
            _producerFactory = producerFactory;
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _emitter = new IlAsyncYieldEmitter(_cts.Token);
            _cancelRegistration = _cts.Token.Register(
                static state => ((IlAsyncYieldEmitter)state!).Cancel(),
                _emitter);
        }

        public object? Current => _current;

        public async ValueTask<bool> MoveNextAsync()
        {
            if (_disposed) return false;

            if (_producerTask is null)
                _producerTask = RunProducerAsync();
            else if (_hasCurrent)
                _emitter.Resume();
            _hasCurrent = false;

            if (_emitter.Reader.TryRead(out var immediate))
            {
                _current = immediate;
                _hasCurrent = true;
                return true;
            }

            while (await _emitter.Reader.WaitToReadAsync(_cts.Token).ConfigureAwait(false))
            {
                if (_emitter.Reader.TryRead(out var item))
                {
                    _current = item;
                    _hasCurrent = true;
                    return true;
                }
            }

            return false;
        }

        private async Task RunProducerAsync()
        {
            try
            {
                await _producerFactory(_emitter).ConfigureAwait(false);
                _emitter.Complete();
            }
            catch (OperationCanceledException) when (_emitter.IsCancellationRequested)
            {
                _emitter.Complete();
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                _emitter.Fail(ex);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            _cts.Cancel();
            if (_producerTask is not null) await _producerTask.ConfigureAwait(false);
            await _cancelRegistration.DisposeAsync().ConfigureAwait(false);
            _cts.Dispose();

            // 与解释器/VM 的提前关闭语义一致：finally 内的异常抛给调用方
            if (_emitter.Failure is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_emitter.Failure).Throw();
            }
        }
    }
}

/// <summary>
/// IL 模式同步生成器（<c>yield</c>）包装：
/// 复用状态机实现完全同步、惰性、0 额外线程占用的 <see cref="IEnumerable{T}"/> / <see cref="IEnumerator{T}"/>。
/// </summary>
public sealed class IlSyncGenerator(Func<IlAsyncYieldEmitter, Task<object?>> producerFactory)
    : IEnumerable<object?>, IEnumerator<object?>
{
    private IlAsyncYieldEmitter _emitter = new(CancellationToken.None, synchronousMode: true);
    private Task<object?>? _producerTask;
    private object? _current;
    private bool _completed;
    private bool _disposed;

    public object? Current => _current;

    public IEnumerator<object?> GetEnumerator() => this;

    IEnumerator IEnumerable.GetEnumerator() => this;

    public bool MoveNext()
    {
        if (_completed || _disposed)
        {
            return false;
        }

        if (_producerTask is null)
        {
            _producerTask = producerFactory(_emitter);
        }
        else
        {
            _emitter.ConsumeYielded();
            _emitter.Resume();
        }

        if (_emitter.HasYielded)
        {
            _current = _emitter.YieldedValue;
            return true;
        }

        _completed = true;
        _current = null;

        if (_producerTask.IsFaulted && _producerTask.Exception is not null)
        {
            var inner = _producerTask.Exception.InnerExceptions.Count == 1
                ? _producerTask.Exception.InnerExceptions[0]
                : _producerTask.Exception;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
        }

        return false;
    }

    /// <summary>推进到下一个元素并返回；若已结束返回 null。</summary>
    public object? Next() => MoveNext() ? _current : null;

    public void Reset()
    {
        Dispose();
        _emitter = new IlAsyncYieldEmitter(CancellationToken.None, synchronousMode: true);
        _producerTask = null;
        _current = null;
        _completed = false;
        _disposed = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_completed && _producerTask is not null)
        {
            if (!_producerTask.IsCompleted)
            {
                // 取消会在当前线程同步恢复状态机，语言 finally 随之执行
                _emitter.Cancel();
            }

            // 与解释器/VM 的 Dispose 语义一致：finally 内的异常抛给调用方
            if (_producerTask.IsFaulted && _producerTask.Exception is not null)
            {
                var inner = _producerTask.Exception.InnerExceptions.Count == 1
                    ? _producerTask.Exception.InnerExceptions[0]
                    : _producerTask.Exception;
                if (inner is GeneratorAbortException)
                {
                    _completed = true;
                    return;
                }

                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
            }
        }

        _completed = true;
    }
}

/// <summary>
/// IL 模式 <c>async for-in</c> 的统一运行期枚举器适配器，
/// 同时兼容 <see cref="IAsyncEnumerable{T}"/> 与普通 <see cref="IEnumerable"/>。
/// </summary>
public sealed class IlAsyncLoopEnumerator : IDisposable
{
    private readonly IAsyncEnumerator<object?>? _asyncEnumerator;
    private readonly Func<Task<bool>>? _genericMoveNext;
    private readonly Func<object?>? _genericCurrent;
    private readonly Func<ValueTask>? _genericDispose;
    private readonly IEnumerator? _syncEnumerator;

    private IlAsyncLoopEnumerator(IAsyncEnumerator<object?> asyncEnumerator)
    {
        _asyncEnumerator = asyncEnumerator;
    }

    private IlAsyncLoopEnumerator(
        Func<Task<bool>> genericMoveNext,
        Func<object?> genericCurrent,
        Func<ValueTask> genericDispose)
    {
        _genericMoveNext = genericMoveNext;
        _genericCurrent = genericCurrent;
        _genericDispose = genericDispose;
    }

    private IlAsyncLoopEnumerator(IEnumerator syncEnumerator)
    {
        _syncEnumerator = syncEnumerator;
    }

    /// <summary>
    /// 按运行时对象形态创建统一的异步循环枚举器。
    /// </summary>
    public static IlAsyncLoopEnumerator Create(object? source)
    {
        if (source is null)
        {
            throw new InvalidOperationError(new SourcePosition(), "async for-in 的目标对象为 null，无法迭代");
        }

        if (source is IAsyncEnumerable<object?> asyncObjEnumerable)
        {
            return new IlAsyncLoopEnumerator(asyncObjEnumerable.GetAsyncEnumerator());
        }

        var asyncEnumInterface = source.GetType()
            .GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>));

        if (asyncEnumInterface is not null)
        {
            var elementType = asyncEnumInterface.GetGenericArguments()[0];
            var getEnumeratorMethod = asyncEnumInterface.GetMethod("GetAsyncEnumerator", [typeof(CancellationToken)])!;
            var enumerator = getEnumeratorMethod.Invoke(source, [CancellationToken.None])!;
            var enumeratorInterface = typeof(IAsyncEnumerator<>).MakeGenericType(elementType);
            var moveNextMethod = enumeratorInterface.GetMethod("MoveNextAsync")!;
            var currentProperty = enumeratorInterface.GetProperty("Current")!;
            var disposeMethod = typeof(IAsyncDisposable).GetMethod("DisposeAsync")!;

            return new IlAsyncLoopEnumerator(
                () => ((ValueTask<bool>)moveNextMethod.Invoke(enumerator, null)!).AsTask(),
                () => currentProperty.GetValue(enumerator),
                () => (ValueTask)disposeMethod.Invoke(enumerator, null)!);
        }

        if (source is IEnumerable syncEnumerable)
        {
            // ReSharper disable once GenericEnumeratorNotDisposed
            return new IlAsyncLoopEnumerator(syncEnumerable.GetEnumerator());
        }

        throw new InvalidOperationError(new SourcePosition(),
            $"async for-in 的目标对象不可枚举，实际类型: {source.GetType().Name}");
    }

    public object? Current
    {
        get
        {
            if (_asyncEnumerator is not null) return _asyncEnumerator.Current;
            if (_genericCurrent is not null) return _genericCurrent();
            return _syncEnumerator?.Current;
        }
    }

    public Task<bool> MoveNextTask()
    {
        if (_asyncEnumerator is not null) return _asyncEnumerator.MoveNextAsync().AsTask();
        if (_genericMoveNext is not null) return _genericMoveNext();
        return Task.FromResult(_syncEnumerator?.MoveNext() ?? false);
    }

    public bool MoveNextBlocking()
    {
        return MoveNextTask().GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        if (_asyncEnumerator is not null)
        {
            _asyncEnumerator.DisposeAsync().AsTask().GetAwaiter().GetResult();
            return;
        }

        if (_genericDispose is not null)
        {
            _genericDispose().AsTask().GetAwaiter().GetResult();
            return;
        }

        (_syncEnumerator as IDisposable)?.Dispose();
    }

    /// <summary>
    /// 单变量迭代时若元素为字典项则取 Key，否则原样返回。
    /// </summary>
    public static object? ExtractSingleOrSelf(object? current)
    {
        if (current is DictionaryEntry entry) return entry.Key;
        if (current is not null)
        {
            var type = current.GetType();
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
            {
                return type.GetProperty("Key")?.GetValue(current);
            }
        }

        return current;
    }

    /// <summary>
    /// 多变量 async for-in 的定长解构：先按目标个数统一校验长度（不足时报与同步解构一致的语言错误），
    /// 再返回取齐后的元素数组，避免逐项提取时越界静默变成 null。
    /// </summary>
    public static object?[] ExtractTupleFixed(object? current, int count)
    {
        if (current is DictionaryEntry entry)
        {
            current = new[] { entry.Key, entry.Value };
        }
        else if (current is not null)
        {
            var type = current.GetType();
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
            {
                current = new[]
                {
                    type.GetProperty("Key")?.GetValue(current),
                    type.GetProperty("Value")?.GetValue(current)
                };
            }
        }

        return Execution.RestDestructuringRuntime.StageTupleFixed(current, count);
    }

    /// <summary>
    /// 从当前元素中按位置提取多变量解构字段（支持 DictionaryEntry / KeyValuePair / ITuple / IList）。
    /// </summary>
    public static object? ExtractItem(object? current, int index)
    {
        if (current is null) return null;

        if (current is DictionaryEntry entry)
        {
            return index == 0 ? entry.Key : index == 1 ? entry.Value : null;
        }

        var type = current.GetType();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
        {
            return index == 0
                ? type.GetProperty("Key")?.GetValue(current)
                : index == 1
                    ? type.GetProperty("Value")?.GetValue(current)
                    : null;
        }

        if (current is ITuple tuple)
        {
            return index >= 0 && index < tuple.Length ? tuple[index] : null;
        }

        if (current is IList list)
        {
            return index >= 0 && index < list.Count ? list[index] : null;
        }

        return index == 0 ? current : null;
    }

    /// <summary>
    /// 普通 for-in 的统一入口：同步集合直接取其枚举器；异步流按完成同步等待，
    /// 让普通 for-in 与 async for-in 一样可以消费 <c>stream</c>。
    /// </summary>
    public static IEnumerator CreateBlockingEnumerator(object? source)
    {
        if (source is null)
        {
            throw new InvalidOperationError(new SourcePosition(), "for-in 的目标对象为 null，无法迭代");
        }

        if (source is IEnumerable syncEnumerable)
        {
            return syncEnumerable.GetEnumerator();
        }

        return new BlockingEnumerator(Create(source));
    }

    // 非泛型 IEnumerator 不继承 IDisposable，for-in 的 finally 按 IDisposable 释放，
    // 必须显式实现才能关闭异步流并触发生成器的 finally。
    private sealed class BlockingEnumerator(IlAsyncLoopEnumerator inner) : IEnumerator, IDisposable
    {
        private object? _current;

        public object? Current => _current;

        public bool MoveNext()
        {
            if (!inner.MoveNextBlocking()) return false;
            _current = inner.Current;
            return true;
        }

        public void Reset() => throw new NotSupportedException();

        public void Dispose() => inner.Dispose();
    }
}
