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
public sealed class NativeAsyncSequenceValue : IAsyncSequenceProvider, IAsyncEnumerable<object?>, IEnumerable<object?>
{
    private readonly Func<CancellationToken, IAsyncEnumerable<object?>> _enumerate;

    public NativeAsyncSequenceValue(Func<CancellationToken, IAsyncEnumerable<object?>> enumerate)
    {
        _enumerate = enumerate;
    }

    public IAsyncEnumerable<object?> EnumerateAsync(CancellationToken cancellationToken) =>
        _enumerate(cancellationToken);

    public IAsyncEnumerator<object?> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        _enumerate(cancellationToken).GetAsyncEnumerator(cancellationToken);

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
            externalToken)(token));
    }

    public static async Task<object?> ToListAsync(
        object? source,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null)
    {
        return await AsyncSequenceRuntime.ToListAsync(
            token => AsyncSequenceRuntime.EnumerateSourceAsync(source, sourceEnumerator, token))
            .ConfigureAwait(false);
    }

    public static async Task<object?> ForEachAsync(
        object? source,
        object? callback,
        Func<object?, IEnumerable<object?>?>? sourceEnumerator = null,
        Func<object?, CancellationToken, Task<object?>>? asyncInvoker = null)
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
