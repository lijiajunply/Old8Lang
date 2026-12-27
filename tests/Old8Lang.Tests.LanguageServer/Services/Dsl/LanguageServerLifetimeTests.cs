using Old8Lang.LanguageServer;

namespace Old8Lang.Tests.LanguageServer.Services.Dsl;

public sealed class LanguageServerLifetimeTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task HalfClose_AllowsPendingInitializationBeforeDisposal()
    {
        var initialized = Signal();
        var closed = Signal();
        var exited = Signal();
        var events = new List<string>();
        CancellationToken token = default;
        var running = LanguageServerLifetime.RunAsync(async cancellation =>
        {
            token = cancellation;
            await initialized.Task.WaitAsync(cancellation);
            events.Add("initialized");
            exited.SetResult();
        }, exited.Task, closed.Task, () => events.Add("disposed"));

        closed.SetResult();
        Assert.Equal((false, false), (running.IsCompleted, token.IsCancellationRequested));
        initialized.SetResult();
        await running.WaitAsync(Limit);
        Assert.Equal(["initialized", "disposed"], events);
        Assert.True(token.IsCancellationRequested);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyOrIdleEof_CancelsPendingWorkAndDisposesOnce(bool initialized)
    {
        var canceled = Signal();
        var never = Signal();
        var disposed = 0;
        var running = LanguageServerLifetime.RunAsync(async token =>
        {
            using var registration = token.Register(() => canceled.TrySetResult());
            if (!initialized)
            {
                await never.Task.WaitAsync(token);
            }
            else
            {
                // 初始化已完成后，取消证明由退出等待持有的同一个 token 发出。
                token.Register(() => canceled.TrySetResult());
            }
        }, never.Task, Task.CompletedTask, () => disposed++, TimeSpan.Zero);

        await running.WaitAsync(Limit);
        await canceled.Task.WaitAsync(Limit);
        Assert.Equal(1, disposed);
        Assert.False(never.Task.IsCompleted);
    }

    [Fact]
    public async Task WaitForExitFault_DuringInitialization_PropagatesAndCleansUp()
    {
        var exited = Signal();
        var never = Signal();
        var failure = new IOException("exit failed");
        var disposed = 0;
        CancellationToken token = default;
        var running = LanguageServerLifetime.RunAsync(async cancellation =>
        {
            token = cancellation;
            await never.Task.WaitAsync(cancellation);
        }, exited.Task, never.Task, () => disposed++);

        exited.SetException(failure);
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => running.WaitAsync(Limit)));
        Assert.Equal(1, disposed);
        Assert.True(token.IsCancellationRequested);
    }

    [Fact]
    public async Task InitializationFault_PropagatesAndDisposesWithoutWaitingForExit()
    {
        var failure = new IOException("initialize failed");
        var never = Signal();
        var disposed = 0;
        var running = LanguageServerLifetime.RunAsync(_ => Task.FromException(failure),
            never.Task, never.Task, () => disposed++);

        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => running.WaitAsync(Limit)));
        Assert.Equal(1, disposed);
        Assert.False(never.Task.IsCompleted);
    }

    [Fact]
    public async Task WaitForExitFault_DuringEofGrace_PropagatesAndDisposes()
    {
        var exited = Signal();
        var failure = new IOException("exit failed during drain");
        var disposed = 0;
        var running = LanguageServerLifetime.RunAsync(_ => Task.CompletedTask,
            exited.Task, Task.CompletedTask, () => disposed++);

        exited.SetException(failure);
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => running.WaitAsync(Limit)));
        Assert.Equal(1, disposed);
    }

    [Fact]
    public async Task Eof_CancelsInitializationBeforeDisposal()
    {
        var never = Signal();
        var events = new List<string>();
        var running = LanguageServerLifetime.RunAsync(async token =>
        {
            try
            {
                await never.Task.WaitAsync(token);
            }
            finally
            {
                events.Add("initialization canceled");
            }
        }, never.Task, Task.CompletedTask, () => events.Add("disposed"), TimeSpan.Zero);

        await running.WaitAsync(Limit);
        Assert.Equal(["initialization canceled", "disposed"], events);
    }

    [Fact]
    public async Task WaitForExitFault_DuringEofDisposal_IsPropagated()
    {
        var exited = Signal();
        var failure = new IOException("dispose exposed exit failure");
        var disposed = 0;
        var running = LanguageServerLifetime.RunAsync(_ => Task.CompletedTask,
            exited.Task, Task.CompletedTask, () =>
            {
                disposed++;
                exited.SetException(failure);
            }, TimeSpan.Zero);

        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => running.WaitAsync(Limit)));
        Assert.Equal(1, disposed);
    }

    [Fact]
    public async Task CallerCancellation_CancelsStartupAndDisposesOnce()
    {
        using var cancellation = new CancellationTokenSource();
        var never = Signal();
        var disposed = 0;
        CancellationToken token = default;
        var running = LanguageServerLifetime.RunAsync(async lifetime =>
        {
            token = lifetime;
            await never.Task.WaitAsync(lifetime);
        }, never.Task, never.Task, () => disposed++, cancellationToken: cancellation.Token);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Limit));
        Assert.Equal(1, disposed);
        Assert.True(token.IsCancellationRequested);
    }

    [Fact]
    public async Task Eof_UncooperativeInitialization_StillDisposesWithinCleanupBudget()
    {
        var initialization = Signal();
        var never = Signal();
        var disposed = 0;
        var running = LanguageServerLifetime.RunAsync(_ => initialization.Task,
            never.Task, Task.CompletedTask, () => disposed++, TimeSpan.Zero);
        try
        {
            await running.WaitAsync(Limit);
            Assert.Equal(1, disposed);
            Assert.False(initialization.Task.IsCompleted);
        }
        finally
        {
            initialization.TrySetResult();
        }
    }

    [Fact]
    public async Task DisposalFault_IsPropagatedAfterLifetimeCancellation()
    {
        var failure = new IOException("dispose failed");
        var never = Signal();
        CancellationToken token = default;
        var disposed = 0;
        var running = LanguageServerLifetime.RunAsync(lifetime =>
        {
            token = lifetime;
            return Task.CompletedTask;
        }, never.Task, Task.CompletedTask, () =>
        {
            disposed++;
            throw failure;
        }, TimeSpan.Zero);

        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => running.WaitAsync(Limit)));
        Assert.Equal((1, true), (disposed, token.IsCancellationRequested));
    }

    [Fact]
    public async Task WaitForExitCancellation_IsPropagatedAndDisposesOnce()
    {
        var disposed = 0;
        var never = Signal();
        var running = LanguageServerLifetime.RunAsync(_ => Task.CompletedTask,
            Task.FromCanceled(new CancellationToken(true)), never.Task, () => disposed++);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Limit));
        Assert.Equal(1, disposed);
        Assert.False(never.Task.IsCompleted);
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
