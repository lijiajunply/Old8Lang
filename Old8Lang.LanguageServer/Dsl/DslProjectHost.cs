using Old8Lang.Tooling.Protocol;

namespace Old8Lang.LanguageServer.Dsl;

/// <summary>
/// 一个项目的插件进程：按需启动，配置变化后重启，连续失败后停用。请求逐个执行，插件不会被并发调用
/// </summary>
internal sealed class DslProjectHost(
    DslHostLauncher launcher,
    Func<bool> isTrusted,
    Action started,
    Action<string> warn) : IDisposable
{
    private const int MaxFailures = 3;
    private static readonly TimeSpan LoadLimit = TimeSpan.FromSeconds(15);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _disposed = new();
    private DslHostConnection? _connection;
    private IReadOnlyList<DslHostPluginStatusDto> _plugins = [];
    private string? _stamp;
    private int _failures;
    private int _nextId;

    /// <summary>当前插件进程编号；没有运行时为空</summary>
    public int? ProcessId => _connection is { IsAlive: true } connection ? connection.ProcessId : null;

    /// <summary>
    /// 执行一个请求。未信任、已停用、超时或失败时返回空；<paramref name="token"/> 取消时抛出取消异常
    /// </summary>
    /// <param name="waitForStart">启动插件进程的时间是否不计入 <paramref name="limit"/></param>
    public async Task<(DslHostResponse Response, IReadOnlyList<DslHostPluginStatusDto> Plugins)?> InvokeAsync(
        DslProjectConfig config,
        DslHostRequest request,
        TimeSpan limit,
        bool waitForStart,
        CancellationToken token)
    {
        // 超时后仍由 RunAsync 继续等待插件响应取消，调用方不必等。
        var work = RunAsync(config, request, limit, waitForStart, token);
        try
        {
            return waitForStart
                ? await work.WaitAsync(token).ConfigureAwait(false)
                : await work.WaitAsync(limit, token).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    private async Task<(DslHostResponse, IReadOnlyList<DslHostPluginStatusDto>)?> RunAsync(
        DslProjectConfig config,
        DslHostRequest request,
        TimeSpan limit,
        bool waitForStart,
        CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _disposed.Token);
        try
        {
            if (!waitForStart)
            {
                linked.CancelAfter(limit);
            }

            await _gate.WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }

        try
        {
            // 启动不随单个请求取消，否则快速输入时永远启动不完。
            if (await EnsureStartedAsync(config).ConfigureAwait(false) is not { } connection)
            {
                return null;
            }

            linked.CancelAfter(limit);
            var response = await connection.SendAsync(request with { Id = ++_nextId }, linked.Token).ConfigureAwait(false);
            _failures = 0;
            return (response, _plugins);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (DslHostFailedException ex)
        {
            RecordFailure(ex.Message);
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<DslHostConnection?> EnsureStartedAsync(DslProjectConfig config)
    {
        if (_stamp != config.Stamp)
        {
            Stop();
            _stamp = config.Stamp;
            _failures = 0;
        }

        if (_connection is { IsAlive: true } running)
        {
            return running;
        }

        Stop();
        if (_failures >= MaxFailures || config.Plugins.Count == 0 || _disposed.IsCancellationRequested || !isTrusted())
        {
            return null;
        }

        try
        {
            var connection = _connection = DslHostConnection.Start(launcher, config.Root);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_disposed.Token);
            limit.CancelAfter(LoadLimit);

            // 撤销信任可能刚好发生在启动期间：发送加载请求之前再确认一次。
            if (!isTrusted())
            {
                Stop();
                return null;
            }

            var loaded = await connection.SendAsync(
                new DslHostRequest(++_nextId, DslHostProtocol.LoadMethod, config.Plugins, config.PackageRoots),
                limit.Token).ConfigureAwait(false);
            _plugins = loaded.Plugins ?? [];
            started();
            return connection;
        }
        catch (Exception ex) when (ex is OperationCanceledException or DslHostFailedException or System.ComponentModel.Win32Exception)
        {
            Stop();
            if (!_disposed.IsCancellationRequested)
            {
                RecordFailure(ex is OperationCanceledException ? "加载 DSL 插件超时" : ex.Message);
            }

            return null;
        }
    }

    private void RecordFailure(string reason)
    {
        Stop();
        if (!_disposed.IsCancellationRequested && ++_failures == MaxFailures)
        {
            warn($"DSL 插件连续失败 {MaxFailures} 次，已停用编辑器功能：{reason}。修改插件配置或更新插件包后会重新启用。");
        }
    }

    private void Stop()
    {
        _connection?.Dispose();
        _connection = null;
    }

    /// <summary>立即结束插件进程，之后不再启动</summary>
    public void Dispose()
    {
        _disposed.Cancel();
        _connection?.Dispose();
    }
}
