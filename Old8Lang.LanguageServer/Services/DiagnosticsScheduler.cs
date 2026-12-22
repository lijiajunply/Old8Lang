using System.Collections.Concurrent;
using Old8Lang.LanguageServer.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 实时诊断调度器配置
/// </summary>
public sealed class DiagnosticsSchedulerOptions
{
    /// <summary>编辑防抖延迟（默认 150ms；设置为 TimeSpan.Zero 时不等待）</summary>
    public TimeSpan DebounceDelay { get; set; } = TimeSpan.FromMilliseconds(150);

    /// <summary>是否在后台线程池执行解析与诊断发布（默认 true）</summary>
    public bool RunInBackground { get; set; } = true;
}

/// <summary>
/// 按文档 URI 隔离的实时诊断防抖与后台调度器。
/// 连续快速编辑时取消先前尚未完成的分析任务，仅对最终稳定版本执行解析并发布诊断，
/// 避免大文件编辑阻塞 LSP 消息循环。
/// </summary>
public sealed class DiagnosticsScheduler(
    DocumentManager documentManager,
    DiagnosticsSchedulerOptions? options = null) : IDisposable
{
    private sealed class PendingState
    {
        public CancellationTokenSource? Cts;
        public long Generation;
        public long LastPublishedVersion;
        public int? LastPublishedDocumentVersion;
        public Lock PublishLock { get; } = new();
    }

    private readonly DiagnosticsSchedulerOptions _options = options ?? new DiagnosticsSchedulerOptions();
    private readonly ConcurrentDictionary<string, PendingState> _states = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private volatile bool _disposed;

    /// <summary>当前生效的防抖延迟</summary>
    public TimeSpan DebounceDelay => _options.DebounceDelay;

    /// <summary>是否在后台线程运行</summary>
    public bool RunInBackground => _options.RunInBackground;

    /// <summary>
    /// 调度一次防抖的后台诊断更新（用于 didChange）。
    /// 立即暂存最新文本并取消该 URI 上之前的挂起任务，避免阻塞消息循环。
    /// 若传入的客户端文档版本号落后于已知最新版本，则直接丢弃。
    /// </summary>
    public Task ScheduleAsync(
        string uri,
        string text,
        Action<string, DocumentParseResult> publishDiagnostics,
        CancellationToken requestCancellation = default,
        int? documentVersion = null)
    {
        // ReSharper disable once InconsistentlySynchronizedField // 热路径读写按既有解释器单线程/volatile 约定处理
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        // 先以 O(1) 暂存最新文本，保证若补全/悬停立即到达能按需拿到最新内容；
        // 若客户端文档版本号已过期则返回 -1，直接丢弃该过期变更。
        var version = documentManager.StageDocumentText(uri, text, documentVersion);
        if (version < 0)
        {
            return Task.CompletedTask;
        }

        if (!_options.RunInBackground && _options.DebounceDelay <= TimeSpan.Zero)
        {
            CancelInternal(uri, resetPublishedVersion: false);
            var immediateResult = documentManager.EnsureUpToDate(uri, requestCancellation);
            if (immediateResult != null)
            {
                TryPublishIfLatest(uri, immediateResult, expectedGeneration: null, publishDiagnostics);
            }
            return Task.CompletedTask;
        }

        CancellationTokenSource cts;
        long generation;
        lock (_gate)
        {
            var state = _states.GetOrAdd(uri, _ => new PendingState());
            CancelAndDispose(state.Cts);
            cts = new CancellationTokenSource();
            state.Cts = cts;
            generation = ++state.Generation;
        }

        var token = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                if (_options.DebounceDelay > TimeSpan.Zero)
                {
                    await Task.Delay(_options.DebounceDelay, token).ConfigureAwait(false);
                }

                if (token.IsCancellationRequested || !IsLatestGeneration(uri, generation))
                {
                    return;
                }

                var result = documentManager.EnsureUpToDate(uri, token);
                if (result == null || token.IsCancellationRequested || !IsLatestGeneration(uri, generation))
                {
                    return;
                }

                // 确认版本号未落后于当前调度版本且仍为文档最新版本
                if (result.Version < version || !documentManager.IsLatestVersion(uri, result))
                {
                    return;
                }

                TryPublishIfLatest(uri, result, generation, publishDiagnostics);
            }
            catch (OperationCanceledException)
            {
                // 被后续编辑或文档关闭取消，正常忽略
            }
            catch (Exception caughtException) when (caughtException is OperationCanceledException or ObjectDisposedException)
            {
                // 后台诊断异常不影响服务器生命周期
            }
        }, CancellationToken.None);

        return Task.CompletedTask;
    }

    /// <summary>
    /// 立即取消该 URI 的挂起防抖并同步解析发布（用于 didOpen / didSave）。
    /// </summary>
    public DocumentParseResult? FlushNow(
        string uri,
        string? text,
        Action<string, DocumentParseResult> publishDiagnostics,
        CancellationToken cancellationToken = default,
        int? documentVersion = null,
        bool resetDocumentVersion = false)
    {
        CancelInternal(uri, resetPublishedVersion: resetDocumentVersion);

        DocumentParseResult? result;
        if (text != null)
        {
            result = documentManager.UpdateDocument(
                uri,
                text,
                cancellationToken,
                documentVersion,
                resetDocumentVersion);
        }
        else
        {
            result = documentManager.EnsureUpToDate(uri, cancellationToken);
        }

        if (result != null)
        {
            TryPublishIfLatest(uri, result, expectedGeneration: null, publishDiagnostics);
        }

        return result;
    }

    /// <summary>
    /// 取消指定 URI 的挂起防抖任务（用于 didClose）。
    /// </summary>
    public void Cancel(string uri)
    {
        CancelInternal(uri, resetPublishedVersion: true);
    }

    private void TryPublishIfLatest(
        string uri,
        DocumentParseResult result,
        long? expectedGeneration,
        Action<string, DocumentParseResult> publishDiagnostics)
    {
        var state = _states.GetOrAdd(uri, _ => new PendingState());
        lock (state.PublishLock)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                if (expectedGeneration.HasValue && state.Generation != expectedGeneration.Value)
                {
                    return;
                }

                if (!documentManager.IsLatestVersion(uri, result))
                {
                    return;
                }

                if (result.Version < state.LastPublishedVersion)
                {
                    return;
                }

                if (result.DocumentVersion.HasValue &&
                    state.LastPublishedDocumentVersion.HasValue &&
                    result.DocumentVersion.Value < state.LastPublishedDocumentVersion.Value)
                {
                    return;
                }

                state.LastPublishedVersion = result.Version;
                if (result.DocumentVersion.HasValue)
                {
                    state.LastPublishedDocumentVersion = result.DocumentVersion;
                }
            }

            publishDiagnostics(uri, result);
        }
    }

    private void CancelInternal(string uri, bool resetPublishedVersion)
    {
        lock (_gate)
        {
            if (_states.TryGetValue(uri, out var state))
            {
                state.Generation++;
                CancelAndDispose(state.Cts);
                state.Cts = null;
                if (resetPublishedVersion)
                {
                    state.LastPublishedVersion = 0;
                    state.LastPublishedDocumentVersion = null;
                }
            }
        }
    }

    private bool IsLatestGeneration(string uri, long generation)
    {
        lock (_gate)
        {
            return _states.TryGetValue(uri, out var state) && state.Generation == generation;
        }
    }

    private static void CancelAndDispose(CancellationTokenSource? cts)
    {
        if (cts == null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (Exception caughtException) when (caughtException is ObjectDisposedException or AggregateException or InvalidOperationException or IOException or System.Net.Sockets.SocketException or OperationCanceledException) {
            // 忽略已释放竞态
        }
        finally
        {
            cts.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var state in _states.Values)
            {
                CancelAndDispose(state.Cts);
                state.Cts = null;
            }
            _states.Clear();
        }
    }
}
