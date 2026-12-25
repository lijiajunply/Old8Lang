using System.Reflection;
using System.Runtime.ExceptionServices;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Execution;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>IL 转译 async scope 的协调入口：复用共享任务登记与故障聚合。</summary>
public static class IlStructuredConcurrency
{
    public static object BeginScope() =>
        BeginScope(StructuredConcurrencyRuntime.CurrentTaskToken);

    public static object BeginScope(CancellationToken externalToken) =>
        StructuredConcurrencyRuntime.BeginScope(
            externalToken.CanBeCanceled ? externalToken : StructuredConcurrencyRuntime.CurrentTaskToken);

    /// <summary>在发起作用域的异步方法内同步恢复外层作用域与任务令牌。</summary>
    public static void EndScope(object handle) => (handle as StructuredConcurrencyRuntime.ScopeHandle)?.Dispose();

    public static object? RegisterTask(Task<object?> task)
    {
        StructuredConcurrencyRuntime.RegisterTask(task);
        return task;
    }

    /// <summary>直接调用路径的统一任务登记入口：非任务结果原样返回。</summary>
    public static object? RegisterTaskResult(object? result)
    {
        switch (result)
        {
            case Task task:
                StructuredConcurrencyRuntime.RegisterTask(task);
                break;
            case TaskLangValue { IsHostTask: false } taskValue:
                StructuredConcurrencyRuntime.RegisterTask(taskValue);
                break;
        }

        return result;
    }

    public static async Task CompleteAsync(object handle, Exception? bodyException, bool completedNormally,
        SourcePosition position)
    {
        if (handle is not StructuredConcurrencyRuntime.ScopeHandle scopeHandle)
            throw new InvalidOperationError(position, "无效的 async scope 句柄");

        if (bodyException is null && !completedNormally)
        {
            await StructuredConcurrencyRuntime.CompleteScopeEarlyExitAsync(scopeHandle, position)
                .ConfigureAwait(false);
            return;
        }

        if (bodyException is null)
        {
            await StructuredConcurrencyRuntime.CompleteScopeSuccessAsync(scopeHandle, position)
                .ConfigureAwait(false);
            return;
        }

        await StructuredConcurrencyRuntime.CompleteScopeFailureAsync(scopeHandle, bodyException, position)
            .ConfigureAwait(false);
    }

    public static async Task CompleteAsync(object handle, Exception? bodyException, SourcePosition position)
    {
        if (handle is not StructuredConcurrencyRuntime.ScopeHandle scopeHandle)
            throw new InvalidOperationError(position, "无效的 async scope 句柄");

        if (bodyException is not null)
        {
            var normalized = bodyException is TargetInvocationException { InnerException: { } inner }
                ? inner
                : bodyException;
            await StructuredConcurrencyRuntime.CompleteScopeFailureAsync(scopeHandle, normalized, position)
                .ConfigureAwait(false);
            return;
        }

        await StructuredConcurrencyRuntime.CompleteScopeSuccessAsync(scopeHandle, position).ConfigureAwait(false);
    }

    public static async Task<object?> AwaitAsync(object? value)
    {
        var token = StructuredConcurrencyRuntime.CurrentScopeToken;
        if (!token.CanBeCanceled)
            return await IlAsyncIntrinsics.AwaitAsync(value).ConfigureAwait(false);
        return await IlAsyncIntrinsics.AwaitAsync(value).WaitAsync(token).ConfigureAwait(false);
    }

    /// <summary>清理等待不受外围异步作用域取消影响。</summary>
    public static Task<object?> AwaitUncancellableAsync(object? value) => IlAsyncIntrinsics.AwaitAsync(value);

}
