using System.Collections;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Concurrency;
using Old8Lang.Error;

namespace Old8Lang.Runtime;

/// <summary>
/// 原生值后端的异步序列值（IL 与虚拟机共用）。
/// IL 的 <c>async for</c> 直接异步枚举；虚拟机现有 <c>async for</c> 走同步
/// <see cref="IEnumerable"/> 桥接，因此这里同时提供阻塞枚举器。
/// </summary>
public sealed class NativeAsyncSequenceValue(Func<CancellationToken, IAsyncEnumerable<object?>> enumerate)
    : IAsyncSequenceProvider, IAsyncEnumerable<object?>, IEnumerable<object?>
{
    public IAsyncEnumerable<object?> EnumerateAsync(CancellationToken cancellationToken) =>
        enumerate(cancellationToken);

    public IAsyncEnumerator<object?> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        enumerate(cancellationToken).GetAsyncEnumerator(cancellationToken);

    public IEnumerator<object?> GetEnumerator() => BlockingEnumerate(CancellationToken.None).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private IEnumerable<object?> BlockingEnumerate(CancellationToken cancellationToken)
    {
        var enumerator = GetAsyncEnumerator(cancellationToken);
        try
        {
            while (enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult())
            {
                yield return enumerator.Current;
            }
        }
        finally
        {
            enumerator.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    public override string ToString() => "AsyncSequence(...)";
}

/// <summary>
/// 原生值后端的异步数据流构造与终结操作。
/// </summary>
public static class NativeAsyncSequenceRuntime
{
    public static NativeAsyncSequenceValue AsAsync(
        object? source,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        if (source is NativeAsyncSequenceValue asyncSequence)
        {
            return asyncSequence;
        }

        return new NativeAsyncSequenceValue(
            token => AsyncSequenceRuntime.EnumerateSourceAsync(source, sourceEnumerator, token));
    }

    public static NativeAsyncSequenceValue ParallelMap(
        object? source,
        object? callback,
        int concurrency,
        int capacity,
        bool ordered,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null,
        Func<object?, CancellationToken, Task<object?>>? asyncInvoker = null)
    {
        ValidatePositive(concurrency, "concurrency");
        ValidatePositive(capacity, "capacity");
        LazySequenceCallbacks.EnsureCallable(callback, "ParallelMap");
        var invoke = asyncInvoker ??
                     ((item, callbackToken) => AsyncSequenceRuntime.InvokeCallbackAsync(
                         callback, item, callbackToken));
        return new NativeAsyncSequenceValue(token => AsyncSequenceRuntime.ParallelMap(
            innerToken => AsyncSequenceRuntime.EnumerateSourceAsync(source, sourceEnumerator, innerToken),
            (item, callbackToken) => invoke(item, callbackToken),
            concurrency,
            capacity,
            ordered)(token));
    }

    public static NativeAsyncSequenceValue Buffer(
        object? source,
        int capacity,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        ValidatePositive(capacity, "capacity");
        return new NativeAsyncSequenceValue(token => AsyncSequenceRuntime.Buffer(
            innerToken => AsyncSequenceRuntime.EnumerateSourceAsync(source, sourceEnumerator, innerToken),
            capacity)(token));
    }

    public static NativeAsyncSequenceValue WithCancellation(
        object? source,
        CancellationToken externalToken,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        return new NativeAsyncSequenceValue(token => AsyncSequenceRuntime.WithCancellation(
            innerToken => AsyncSequenceRuntime.EnumerateSourceAsync(source, sourceEnumerator, innerToken),
            // ReSharper disable once PossiblyMistakenUseOfCancellationToken
            externalToken)(token));
    }

    // 语言自身的序列任务。其取消来自脚本令牌，await 时应得到语言的取消错误，不能与宿主任务的取消混同。
    private static readonly ConditionalWeakTable<Task, object> SequenceTasks = new();

    /// <summary>任务是否由 <c>ToListAsync</c>、<c>ForEachAsync</c> 产生。</summary>
    internal static bool IsSequenceTask(Task task) => SequenceTasks.TryGetValue(task, out _);

    public static Task<object?> ToListAsync(
        object? source,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null) =>
        MarkSequenceTask(ToListCoreAsync(source, sourceEnumerator));

    public static Task<object?> ForEachAsync(
        object? source,
        object? callback,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null,
        Func<object?, CancellationToken, Task<object?>>? asyncInvoker = null)
    {
        // 虚拟机回调在调用时检查，空序列也不能接受不可调用的值。
        if (asyncInvoker is not null) LazySequenceCallbacks.EnsureCallable(callback, "ForEachAsync");
        return MarkSequenceTask(ForEachCoreAsync(source, callback, sourceEnumerator, asyncInvoker));
    }

    private static Task<object?> MarkSequenceTask(Task<object?> task)
    {
        SequenceTasks.AddOrUpdate(task, task);
        return task;
    }

    private static async Task<object?> ToListCoreAsync(
        object? source,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator)
    {
        return await AsyncSequenceRuntime.ToListAsync(
            token => AsyncSequenceRuntime.EnumerateSourceAsync(source, sourceEnumerator, token))
            .ConfigureAwait(false);
    }

    private static async Task<object?> ForEachCoreAsync(
        object? source,
        object? callback,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator,
        Func<object?, CancellationToken, Task<object?>>? asyncInvoker)
    {
        var invoke = asyncInvoker ??
                     ((item, callbackToken) => AsyncSequenceRuntime.InvokeCallbackAsync(
                         callback, item, callbackToken));
        return await AsyncSequenceRuntime.ForEachAsync(
            token => AsyncSequenceRuntime.EnumerateSourceAsync(source, sourceEnumerator, token),
            (item, token) => invoke(item, token)).ConfigureAwait(false);
    }

    public static CancellationToken ToCancellationToken(object? value)
    {
        return value switch
        {
            CancellationToken token => token,
            CancellationTokenLangValue langValue => langValue.Token,
            CancellationTokenSourceLangValue sourceValue => sourceValue.Token.Token,
            int ctsId => ResourceManager.GetCancellationToken(ctsId),
            IntLangValue ctsId => ResourceManager.GetCancellationToken(ctsId.Value),
            _ => throw new TypeError(new SourcePosition(),
                $"类型不匹配: WithCancellation 的 token 必须是取消令牌，但得到 {value?.GetType().Name ?? "null"}")
        };
    }

    public static int ToIntArgument(object? value, string name)
    {
        return value switch
        {
            int intValue => intValue,
            long longValue when longValue is >= int.MinValue and <= int.MaxValue => (int)longValue,
            IntLangValue langValue => langValue.Value,
            _ => throw new TypeError(new SourcePosition(),
                $"类型不匹配: {name} 必须是整数，但得到 {value?.GetType().Name ?? "null"}")
        };
    }

    public static bool ToBoolArgument(object? value, string name)
    {
        return value switch
        {
            bool boolValue => boolValue,
            BoolLangValue langValue => langValue.Value,
            _ => throw new TypeError(new SourcePosition(),
                $"类型不匹配: {name} 必须是布尔值，但得到 {value?.GetType().Name ?? "null"}")
        };
    }

    private static void ValidatePositive(int value, string name)
    {
        if (value <= 0)
        {
            throw new ArgumentError(new SourcePosition(), $"{name} 必须大于 0");
        }
    }
}
