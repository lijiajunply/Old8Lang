using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>Roslyn 转译 async/await 与异常转换辅助。</summary>
public static class IlAsyncIntrinsics
{
    public static async Task<object?> AwaitAsync(object? value)
    {
        switch (value)
        {
            case Task<object?> objectTask:
                return await objectTask.ConfigureAwait(false);
            case Task<LangValueType> langTask:
                return IlDynamicIntrinsics.UnwrapResult(await langTask.ConfigureAwait(false));
            case Task task:
                await task.ConfigureAwait(false);
                return HostTaskBridge.ReadResult(task) is var result and not VoidLangValue ? result : null;
            case TaskLangValue taskValue:
            {
                var languageResult = await taskValue.AwaitAsync().ConfigureAwait(false);
                if (taskValue.WhenAllResultAsArray && languageResult is ListLangValue listValue)
                {
                    return listValue.Values.Select(IlValueBridge.Unwrap).ToArray();
                }
                return IlDynamicIntrinsics.UnwrapResult(languageResult);
            }
            default:
                throw new TypeError(new SourcePosition(), "Task", value?.GetType().Name ?? "null",
                    "await 只能用于 Task 类型");
        }
    }

    public static object? AwaitBlocking(object? value) => AwaitAsync(value).GetAwaiter().GetResult();

    public static async Task<object?> SafeInvokeInstanceAsync(
        object? receiver,
        string methodName,
        Func<Task<object?[]>> argumentsFactory,
        SourcePosition position,
        IRuntimeContext? manager = null,
        KeyValuePair<string, object?>[]? namedArguments = null,
        string? callerClassName = null,
        string[]? callerClassChain = null)
    {
        if (IlDynamicIntrinsics.IsNull(receiver)) return null;
        var arguments = await argumentsFactory().ConfigureAwait(false);
        return IlStructuredConcurrency.RegisterTaskResult(
            IlBuiltInBridge.InvokeInstance(receiver, methodName, arguments, position, manager, namedArguments,
                callerClassName, callerClassChain));
    }

    public static async Task<object?> NullishCoalesceAsync(object? left, Func<Task<object?>> rightFactory)
    {
        if (!IlDynamicIntrinsics.IsNull(left)) return left;
        return await rightFactory().ConfigureAwait(false);
    }

    public static async Task<object?> ConditionAsync(bool condition,
        Func<Task<object?>> whenTrue, Func<Task<object?>> whenFalse) =>
        condition
            ? await whenTrue().ConfigureAwait(false)
            : await whenFalse().ConfigureAwait(false);

    public static async Task<object?> BuildCollectionAsync(
        Func<Task<object?>>[] factories,
        bool[] isSpread,
        bool asArray)
    {
        var values = new List<object?>();
        for (var i = 0; i < factories.Length; i++)
        {
            var item = await factories[i]().ConfigureAwait(false);
            if (i < isSpread.Length && isSpread[i])
            {
                foreach (var spreadItem in IlDynamicIntrinsics.SnapshotSpread(item))
                {
                    values.Add(spreadItem);
                }
            }
            else
            {
                values.Add(item);
            }
        }

        return asArray ? values.ToArray() : values;
    }

    public static async IAsyncEnumerable<object?> EnumerateAsync(object? source)
    {
        if (source is Task<object?> task)
        {
            source = await task.ConfigureAwait(false);
        }

        if (source is IAsyncEnumerable<object?> asyncEnumerable)
        {
            await foreach (var item in asyncEnumerable.ConfigureAwait(false))
            {
                yield return item;
            }

            yield break;
        }

        foreach (var item in IlDynamicIntrinsics.Enumerate(source))
        {
            yield return item;
        }
    }

    public static IEnumerable<object?> EnumerateBlocking(object? source)
    {
        if (source is IAsyncEnumerable<object?> asyncEnumerable)
        {
            var enumerator = asyncEnumerable.GetAsyncEnumerator();
            try
            {
                while (enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult())
                {
                    yield return enumerator.Current!;
                }
            }
            finally
            {
                enumerator.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }

            yield break;
        }

        if (source is Task<object?> task)
        {
            source = task.GetAwaiter().GetResult();
            if (source is IAsyncEnumerable<object?> innerAsync)
            {
                var enumerator = innerAsync.GetAsyncEnumerator();
                try
                {
                    while (enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult())
                    {
                        yield return enumerator.Current!;
                    }
                }
                finally
                {
                    enumerator.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }

                yield break;
            }
        }

        foreach (var item in IlDynamicIntrinsics.Enumerate(source))
        {
            yield return item;
        }
    }

    public static object? ThrowLanguage(object? value, SourcePosition position)
    {
        throw LangErrorRuntime.CreateLanguageThrowException(IlValueBridge.Wrap(value), position);
    }

    public static object? ThrowRethrow(SourcePosition position)
    {
        throw LangErrorRuntime.CreateRethrowException(position);
    }

    public static bool IsLanguageException(Exception exception) =>
        exception is Old8Lang.Error.Old8Exception or LangThrownException;

    public static object? NormalizeCatchValue(Exception exception) => ExceptionWrapper.Bind(exception);

    public static async Task<object?> SafeIndexAsync(object? collection, Func<Task<object?>> keyFactory)
    {
        if (IlDynamicIntrinsics.IsNull(collection)) return null;
        return IlDynamicIntrinsics.GetIndexSafe(collection, await keyFactory().ConfigureAwait(false));
    }
}
