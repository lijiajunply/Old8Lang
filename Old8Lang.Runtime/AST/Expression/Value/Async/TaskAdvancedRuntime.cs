using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// B7 任务超时与工厂重试的共享实现（解释器 / IL / 虚拟机共用语义）。
/// </summary>
public static class TaskAdvancedRuntime
{
    public static int RequireTimeoutMilliseconds(LangValueType value, SourcePosition position)
    {
        switch (value)
        {
            case IntLangValue integer:
                if (integer.Value < 0)
                    throw new ArgumentError(position, "WithTimeout 的超时必须是非负值");
                return integer.Value;
            case TimeSpanLangValue span:
                if (span.Value < TimeSpan.Zero)
                    throw new ArgumentError(position, "WithTimeout 的时长不能为负");
                if (span.TotalMilliseconds > int.MaxValue)
                    throw new ArgumentError(position, "WithTimeout 的时长超出支持范围");
                return (int)Math.Ceiling(span.TotalMilliseconds);
            default:
                throw new TypeError(position, "int 或 TimeSpan", value.TypeToString());
        }
    }

    public static int RequireDelayMilliseconds(LangValueType value, SourcePosition position)
    {
        switch (value)
        {
            case NullLangValue:
                return 0;
            case IntLangValue integer:
                if (integer.Value < 0)
                    throw new ArgumentError(position, "Task.Retry 的 delay 不能为负");
                return integer.Value;
            case TimeSpanLangValue span:
                if (span.Value < TimeSpan.Zero)
                    throw new ArgumentError(position, "Task.Retry 的 delay 不能为负");
                if (span.TotalMilliseconds > int.MaxValue)
                    throw new ArgumentError(position, "Task.Retry 的 delay 超出支持范围");
                return (int)Math.Ceiling(span.TotalMilliseconds);
            default:
                throw new TypeError(position, "int 或 TimeSpan", value.TypeToString());
        }
    }

    public static CancellationToken ResolveToken(LangValueType? value, SourcePosition position)
    {
        if (value is null or NullLangValue)
            return CancellationToken.None;

        return value switch
        {
            CancellationTokenLangValue token => token.Token,
            CancellationTokenSourceLangValue source => source.Token.Token,
            IntLangValue ctsId => Old8Lang.Concurrency.ResourceManager.GetCancellationToken(ctsId.Value),
            _ => throw new TypeError(position,
                $"Task.Retry 的 token 必须是取消令牌，但得到 {value.TypeToString()}")
        };
    }

    public static TaskLangValue WithTimeout(TaskLangValue task, LangValueType timeoutValue, SourcePosition position)
    {
        var timeoutMs = RequireTimeoutMilliseconds(timeoutValue, position);

        // 已完成任务优先，即使超时为 0 也直接交付原结果/故障/取消。
        if (task.Task.IsCompleted)
            return new TaskLangValue(task.Task, task.CancellationToken, position);

        ObserveLateFault(task.Task);

        if (timeoutMs == 0)
        {
            var immediate = System.Threading.Tasks.Task.FromException<LangValueType>(
                new TimeoutError(position, "Task.WithTimeout 超时（0ms）：任务尚未完成"));
            return new TaskLangValue(immediate, task.CancellationToken, position);
        }

        var waitTask = WaitWithTimeoutAsync(task, timeoutMs, position);
        return new TaskLangValue(waitTask, task.CancellationToken, position);
    }

    private static async Task<LangValueType> WaitWithTimeoutAsync(TaskLangValue task, int timeoutMs,
        SourcePosition position)
    {
        var delayTask = System.Threading.Tasks.Task.Delay(timeoutMs);
        var completed = await System.Threading.Tasks.Task.WhenAny(task.Task, delayTask);

        // 完成任务优先：两者同时完成时取原任务结果。
        if (task.Task.IsCompleted)
            return await task.Task;

        throw new TimeoutError(position, $"Task.WithTimeout 超时（{timeoutMs}ms）");
    }

    private static void ObserveLateFault(Task task)
    {
        _ = task.ContinueWith(
            static t => _ = t.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    public static TaskLangValue ExecuteRetry(
        int attempts,
        int delayMs,
        CancellationToken token,
        SourcePosition position,
        Func<CancellationToken, Task<LangValueType>> invokeFactory,
        Func<LangValueType, CancellationToken, Task<bool>> shouldRetry)
    {
        var retryTask = System.Threading.Tasks.Task.Run(async () =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();

            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    return await invokeFactory(token);
                }
                catch (OperationCanceledException)
                {
                    if (token.IsCancellationRequested)
                        throw new OperationCancelledError(position, "Task.Retry");
                    throw;
                }
                catch (Exception ex) when (ex is not OperationCancelledError)
                {
                    if (token.IsCancellationRequested)
                        throw new OperationCancelledError(position, "Task.Retry");

                    if (attempt >= attempts)
                        throw;

                    var errorValue = ToErrorValue(ex, position);
                    bool retry;
                    try
                    {
                        retry = await shouldRetry(errorValue, token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw new OperationCancelledError(position, "Task.Retry");
                    }
                    catch (Exception predicateError)
                    {
                        if (predicateError is Old8Exception old8Predicate &&
                            old8Predicate.ErrorCode == OperationCancelledError.ErrorCode)
                            throw;
                        throw new CustomError(new VoidLangValue(position),
                            $"Task.Retry 的 shouldRetry 回调异常: {predicateError.Message}");
                    }

                    if (!retry)
                        throw;

                    if (delayMs > 0)
                    {
                        try
                        {
                            await System.Threading.Tasks.Task.Delay(delayMs, token);
                        }
                        catch (OperationCanceledException)
                        {
                            throw new OperationCancelledError(position, "Task.Retry");
                        }
                    }
                }
            }

            throw new CustomError(new VoidLangValue(position), "Task.Retry 执行失败");
        }, CancellationToken.None);

        // 取消由重试任务自身映射为 OperationCancelledError；外层再带令牌会让 await 的入口检查
        // 抢先抛出宿主 OperationCanceledException，三种模式看到不同的取消类型。
        var result = new TaskLangValue(retryTask, CancellationToken.None, position);
        ObserveLateFault(retryTask);
        return result;
    }

    private static bool IsLangCallable(LangValueType value) =>
        value is FuncLangValue or AsyncFuncLangValue;

    public static Task<LangValueType> InvokeFactoryWithLangFunction(LangValueType factory,
        CancellationToken token, SourcePosition position)
    {
        return System.Threading.Tasks.Task.Run(async () =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            token.ThrowIfCancellationRequested();

            LangValueType raw;
            if (factory is AsyncFuncLangValue asyncFactory)
            {
                var asyncTask = asyncFactory.RunAsync(new VariateManager(), [], token);
                return await asyncTask.AwaitAsync(token);
            }

            raw = ((FuncLangValue)factory).Run(new VariateManager(), []);
            if (raw is not TaskLangValue languageTask)
                throw new TypeError(position, "Task", raw.TypeToString());
            return await languageTask.AwaitAsync(token);
        }, CancellationToken.None);
    }

    public static async Task<bool> InvokePredicateWithLangFunction(LangValueType predicate,
        LangValueType error, CancellationToken token, SourcePosition position)
    {
        var raw = await System.Threading.Tasks.Task.Run(async () =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            token.ThrowIfCancellationRequested();

            if (predicate is AsyncFuncLangValue asyncPredicate)
            {
                var asyncTask = asyncPredicate.RunAsync(new VariateManager(),
                    [new ValueExpression(error)], token);
                return await asyncTask.AwaitAsync(token);
            }

            return ((FuncLangValue)predicate).Run(new VariateManager(), new List<LangExpression> { error });
        }, CancellationToken.None);

        if (raw is BoolLangValue boolean)
            return boolean.Value;

        throw new TypeError(position, "bool", raw.TypeToString());
    }

    public static LangValueType ToErrorValue(Exception exception, SourcePosition position)
    {
        if (exception is Old8Exception old8)
            return new ErrorLangValue(old8);
        return new ErrorLangValue(new CustomError(new VoidLangValue(position), exception.Message));
    }

    public static TaskLangValue RetryFromLangCallables(
        IReadOnlyList<LangValueType> args, SourcePosition position)
    {
        if (args.Count < 2 || args.Count > 5)
            throw new ArgumentError(position,
                $"Task.Retry 期望 2-5 个参数(factory, attempts, delay, shouldRetry, token)，但提供了 {args.Count} 个");

        if (!IsLangCallable(args[0]))
            throw new TypeError(position, "function", args[0].TypeToString());

        if (args[1] is not IntLangValue attemptsValue)
            throw new TypeError(position, "int", args[1].TypeToString());

        if (attemptsValue.Value < 1)
            throw new ArgumentError(position, "Task.Retry 的 attempts 必须至少为 1");

        var delayMs = args.Count > 2 ? RequireDelayMilliseconds(args[2], position) : 0;
        var predicate = args.Count > 3 ? args[3] : null;
        if (predicate is null or NullLangValue)
            throw new ArgumentError(position, "Task.Retry 的 shouldRetry 谓词必填");
        if (!IsLangCallable(predicate))
            throw new TypeError(position, "function", predicate.TypeToString());

        var token = ResolveToken(args.Count > 4 ? args[4] : null, position);

        return ExecuteRetry(
            attemptsValue.Value,
            delayMs,
            token,
            position,
            ct => InvokeFactoryWithLangFunction(args[0], ct, position),
            (error, ct) => InvokePredicateWithLangFunction(predicate, error, ct, position));
    }
}
