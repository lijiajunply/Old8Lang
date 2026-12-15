namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 语言服务器在 initialize/initialized 之后才设置工作区根目录；
/// 该门禁让首批请求等待根目录就绪，避免把“尚未设置根目录”误报为索引为空。
/// </summary>
public sealed class WorkspaceInitializationGate
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task WaitAsync(CancellationToken cancellationToken = default)
    {
        return _ready.Task.WaitAsync(cancellationToken);
    }

    public void MarkReady()
    {
        _ready.TrySetResult();
    }
}
