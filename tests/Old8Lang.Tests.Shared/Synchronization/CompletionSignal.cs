namespace Old8Lang.Tests.Shared.Synchronization;

/// <summary>确定性完成信号，替代 Sleep 轮询。</summary>
public sealed class CompletionSignal
{
    private readonly TaskCompletionSource _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Completed => _completion.Task;

    public void Set() => _completion.TrySetResult();

    public async Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        try
        {
            await _completion.Task.WaitAsync(timeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"在 {timeout} 内未收到完成信号。");
        }
    }
}
