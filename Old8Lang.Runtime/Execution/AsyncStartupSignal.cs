namespace Old8Lang.Execution;

/// <summary>
/// 异步调用 eager 启动的同步信号。
/// 调用方等待执行体跑完同步段（到达首个实际等待或整体结束），
/// 保证同步段副作用在 async 调用返回前可见；之后的调度顺序不做保证。
/// </summary>
public sealed class AsyncStartupSignal : IDisposable
{
    private readonly ManualResetEventSlim _reached = new(false);
    private int _signaled;

    /// <summary>标记同步段已结束（到达首个等待点或执行体完成），可重复调用。</summary>
    public void Signal()
    {
        if (Interlocked.Exchange(ref _signaled, 1) == 0)
        {
            _reached.Set();
        }
    }

    /// <summary>阻塞调用方直到执行体到达首个等待点或整体完成。</summary>
    public void WaitUntilStarted() => _reached.Wait();

    public void Dispose() => _reached.Dispose();
}

/// <summary>
/// 当前异步函数体的执行上下文信号。
/// 用 AsyncLocal 而不是绑定到变量管理器：执行体调用的闭包/克隆管理器
/// 与嵌套函数都能看到同一信号，避免漏触发导致发起调用方永久等待。
/// </summary>
public static class AsyncStartupContext
{
    private static readonly AsyncLocal<AsyncStartupSignal?> Current = new();

    /// <summary>当前线程/执行上下文中正在执行的异步函数体信号。</summary>
    public static AsyncStartupSignal? Active
    {
        get => Current.Value;
        set => Current.Value = value;
    }

    /// <summary>放行发起当前 async 调用的线程（没有活动信号时不做任何事）。</summary>
    public static void Signal() => Current.Value?.Signal();
}
