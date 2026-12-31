using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Expression.Value;

public partial class TaskLangValue
{
    /// <summary>
    /// 创建延迟执行的任务
    /// </summary>
    public static TaskLangValue Delay(int delayMs, CancellationToken cancellationToken = default,
        SourcePosition position = default)
    {
        var delayTask = System.Threading.Tasks.Task.Delay(delayMs, cancellationToken)
            .ContinueWith(LangValueType (_) => new VoidLangValue(position), cancellationToken);
        return new TaskLangValue(delayTask, cancellationToken, position);
    }

    /// <summary>
    /// 创建一个包含指定结果的已完成 Task
    /// </summary>
    public static TaskLangValue FromResult(LangValueType result, SourcePosition position = default)
    {
        var fromResultTask = System.Threading.Tasks.Task.FromResult(result);
        return new TaskLangValue(fromResultTask, CancellationToken.None, position)
        {
            UseUnderlyingStatus = true
        };
    }

    /// <summary>
    /// 在线程池上运行一个函数，并返回一个表示该操作的 Task
    /// </summary>
    public static TaskLangValue Run(FuncLangValue func, CancellationToken cancellationToken = default,
        SourcePosition position = default)
    {
        // 在线程池上执行函数
        // func 已经是一个包含 CapturedScope 的闭包函数
        // 我们直接调用 func.Run(manager, []) 来执行它
        var runTask = System.Threading.Tasks.Task.Run(() =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            // 创建一个临时的 VariateManager，用于函数调用
            // func 内部会使用它自己的 CapturedScope
            var tempManager = new VariateManager();

            // 调用函数，传入空参数列表
            return func.Run(tempManager, []);
        }, cancellationToken);
        return new TaskLangValue(runTask, cancellationToken, position);
    }

    /// <summary>
    /// 任务完成后执行下一个任务
    /// </summary>
    public TaskLangValue ThenTask(Func<LangValueType, TaskLangValue> continuation, SourcePosition position = default)
    {
        var thenTask = Task.ContinueWith(async t =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            ThrowIfWhenAllCanceled(t);

            if (t.IsCanceled)
                return await TaskLangValue.CanceledTask<LangValueType>(t);

            if (t.IsFaulted)
            {
                throw (t.Exception?.InnerException ?? t.Exception)!;
            }

            var result = continuation(t.Result);
            return await result.AwaitAsync(_cancellationToken);
        }, _cancellationToken).Unwrap();
        return new TaskLangValue(thenTask, _cancellationToken, position)
        {
            UseUnderlyingStatus = true
        };
    }

    /// <summary>
    /// 为任务添加超时限制
    /// </summary>
    public TaskLangValue WithTimeout(int timeoutMs) =>
        TaskAdvancedRuntime.WithTimeout(this, new IntLangValue(timeoutMs, Position), Position);

    /// <summary>
    /// 实现任务重试机制
    /// </summary>
    public TaskLangValue RetryTask(int retryCount, int delayMs = 0, SourcePosition position = default)
    {
        var retryTask = System.Threading.Tasks.Task.Run(async () =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            Exception? lastException = null;

            for (int i = 0; i <= retryCount; i++)
            {
                _cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    return await Task;
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    lastException = ex;

                    if (i < retryCount)
                    {
                        // 重试前延迟
                        await System.Threading.Tasks.Task.Delay(delayMs, _cancellationToken);
                    }
                }
            }

            // 重试次数耗尽，抛出最后一次异常
            throw lastException ?? new Exception("任务执行失败，重试次数耗尽");
        }, _cancellationToken);

        return new TaskLangValue(retryTask, _cancellationToken, position);
    }
}
