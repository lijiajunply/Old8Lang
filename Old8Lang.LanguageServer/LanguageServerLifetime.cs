namespace Old8Lang.LanguageServer;

/// <summary>输入 EOF 只启动有界宽限；它不是请求处理或输出刷新的完成信号。</summary>
internal static class LanguageServerLifetime
{
    internal static async Task RunAsync(
        Func<CancellationToken, Task> initialize,
        Task waitForExit,
        Task inputClosed,
        Action dispose,
        TimeSpan? eofGrace = null,
        CancellationToken cancellationToken = default,
        TimeProvider? timeProvider = null)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task? session = null;
        try
        {
            session = CompleteAsync();
            var first = await Task.WhenAny(session, waitForExit, inputClosed).WaitAsync(cancellationToken);
            if (first == inputClosed)
            {
                await inputClosed.WaitAsync(cancellationToken); // 此时已完成，不会再等待；输入读取错误也必须传播。
                // 保留输出端，让已读取的完整请求和初始化有机会完成。
                // 空 EOF、缺少 initialized、空闲连接都只等待这一个预算。
                using var grace = new CancellationTokenSource();
                var deadline = Task.Delay(eofGrace ?? TimeSpan.FromSeconds(5), timeProvider ?? TimeProvider.System, grace.Token);
                var drained = await Task.WhenAny(session, waitForExit, deadline).WaitAsync(cancellationToken);
                await grace.CancelAsync();
                if (drained == deadline)
                {
                    return;
                }

                await drained;
            }
            else
            {
                await first; // 特别是 WaitForExit 的故障不能被 WhenAny 吞掉。
            }
        }
        finally
        {
            var exitCompleted = waitForExit.IsCompleted;
            // 先停止初始化等待，再释放本服务器及其拥有的插件；不按 PID 搜索或终止其他进程。
            try
            {
                await lifetime.CancelAsync();
                if (session is not null)
                {
                    // 通常初始化会响应取消。为它留出有界的收尾机会再释放其服务。
                    // 不合作的初始化不能让空 EOF 永远挂住。
                    using var cleanup = new CancellationTokenSource();
                    await Task.WhenAny(session, Task.Delay(TimeSpan.FromSeconds(1), cleanup.Token));
                    await cleanup.CancelAsync();
                    if (session.IsCompleted)
                    {
                        try
                        {
                            await session;
                        }
                        catch (OperationCanceledException) when (session.IsCanceled && lifetime.IsCancellationRequested)
                        {
                            // 只接收本生命周期主动停止的会话；原来的退出任务在下面单独检查。
                        }
                    }
                }
            }
            finally
            {
                try
                {
                    dispose();
                }
                finally
                {
                    if (session is not null)
                    {
                        Observe(session);
                    }

                    Observe(waitForExit);
                }
            }

            // Dispose 期间结束的退出任务同样需要检查；不等待一个永远不会完成的退出任务。
            if (exitCompleted || waitForExit.IsFaulted)
            {
                // 退出任务归服务器所有。此时它已完成，这里只取出结果，原异常或取消原样传播。
                await waitForExit.WaitAsync(CancellationToken.None);
            }
        }

        async Task CompleteAsync()
        {
            await initialize(lifetime.Token);
            await waitForExit.WaitAsync(lifetime.Token);
        }
    }

    private static void Observe(Task task)
    {
        // 初始化可能在 Dispose 后才结束。始终观察晚到故障，避免遗留未观察异常。
        _ = task.ContinueWith(completed => _ = completed.Exception,
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
