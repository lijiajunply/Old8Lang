namespace Old8Lang.Execution;

/// <summary>
/// 异步任务启动策略：桌面默认使用线程池，单线程 WASM 宿主注入协作调度器。
/// </summary>
public interface IAsyncTaskScheduler
{
    Task<T> RunAsync<T>(Func<Task<T>> action);
    Task RunAsync(Func<Task> action);
    Task<T> Run<T>(Func<T> action);
}

/// <summary>桌面默认调度器：沿用 <see cref="Task.Run{TResult}(Func{TResult})"/>。</summary>
public sealed class DefaultAsyncTaskScheduler : IAsyncTaskScheduler
{
    public static DefaultAsyncTaskScheduler Instance { get; } = new();

    public Task<T> RunAsync<T>(Func<Task<T>> action) => Task.Run(action);
    public Task RunAsync(Func<Task> action) => Task.Run(action);
    public Task<T> Run<T>(Func<T> action) => Task.Run(action);
}

/// <summary>
/// 单线程协作调度器：不创建线程/线程池工作项，直接在调用线程启动任务并依靠 await 让出事件循环。
/// </summary>
public sealed class CooperativeAsyncTaskScheduler : IAsyncTaskScheduler
{
    public static CooperativeAsyncTaskScheduler Instance { get; } = new();

    public Task<T> RunAsync<T>(Func<Task<T>> action) => action();
    public Task RunAsync(Func<Task> action) => action();
    public Task<T> Run<T>(Func<T> action)
    {
        try
        {
            return Task.FromResult(action());
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return Task.FromException<T>(ex);
        }
    }
}
