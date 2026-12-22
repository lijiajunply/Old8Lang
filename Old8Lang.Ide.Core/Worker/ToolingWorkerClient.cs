using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Core.Worker;

/// <summary>
/// 独立 <c>Old8Lang.Tooling.Worker</c> 子进程客户端（NDJSON over stdio）。
/// 用于纯构建、VM 字节码快照与 IL 反汇编快照，隔离编译全局状态并在超时/崩溃时可安全重启。
/// </summary>
public sealed class ToolingWorkerClient(ToolPathsResolver pathsResolver) : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = ToolingProtocolConstants.JsonOptions;

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<WorkerResponseEnvelope>> _pending = new();
    private Process? _process;
    private CancellationTokenSource? _readCts;
    private Task? _readTask;

    public bool IsRunning => _process is { HasExited: false };

    public event Action<string>? WorkerStderrReceived;

    public async Task EnsureStartedAsync(string? workingDirectory = null, CancellationToken ct = default)
    {
        if (IsRunning) return;
        await StartAsync(workingDirectory, ct);
    }

    public async Task StartAsync(string? workingDirectory = null, CancellationToken ct = default)
    {
        await StopAsync();

        var psi = pathsResolver.CreateWorkerStartInfo(workingDirectory);
        _process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 Old8Lang.Tooling.Worker 进程。");
        _process.EnableRaisingEvents = true;
        _process.Exited += (_, _) => FailAllPending(new IOException("Old8Lang.Tooling.Worker 进程已意外退出。"));

        _ = Task.Run(async () =>
        {
            try
            {
                while (_process is { HasExited: false })
                {
                    var line = await _process.StandardError.ReadLineAsync();
                    if (line is null) break;
                    WorkerStderrReceived?.Invoke(line);
                }
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) { Trace.TraceWarning("{0}", caughtException); }
        });

        _readCts = new CancellationTokenSource();
        _readTask = Task.Run(() => ReadLoopAsync(_process.StandardOutput, _readCts.Token));

        var ping = await PingAsync(ct);
        if (ping is null)
        {
            throw new InvalidOperationException("Old8Lang.Tooling.Worker Ping 握手失败。");
        }
    }

    public async Task<WorkerPingResponseDto?> PingAsync(CancellationToken ct = default)
    {
        var resp = await SendAsync(ToolingProtocolConstants.WorkerPingMethod, null, ct);
        if (!resp.Success || string.IsNullOrWhiteSpace(resp.PayloadJson))
        {
            return null;
        }

        return JsonSerializer.Deserialize<WorkerPingResponseDto>(resp.PayloadJson, JsonOptions);
    }

    public async Task<BuildResultDto> BuildAsync(BuildRequestDto request, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        await EnsureStartedAsync(request.RootDirectory, ct);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout ?? TimeSpan.FromSeconds(60));

        try
        {
            var payload = JsonSerializer.Serialize(request, JsonOptions);
            var resp = await SendAsync(ToolingProtocolConstants.WorkerBuildMethod, payload, timeoutCts.Token);
            if (!resp.Success || string.IsNullOrWhiteSpace(resp.PayloadJson))
            {
                return new BuildResultDto(
                    ToolingProtocolConstants.ProtocolVersion,
                    Guid.NewGuid().ToString("N")[..8],
                    request.RequestId,
                    request.InputFingerprint ?? "",
                    request.Mode,
                    false,
                    "error",
                    resp.Error ?? "Worker 返回空响应。",
                    0,
                    0,
                    [],
                    new Dictionary<string, string>());
            }

            return JsonSerializer.Deserialize<BuildResultDto>(resp.PayloadJson, JsonOptions)
                ?? throw new InvalidOperationException("无法反序列化 BuildResultDto。");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // 超时无法合作取消时重启 Worker，避免僵死进程
            await StopAsync();
            return new BuildResultDto(
                ToolingProtocolConstants.ProtocolVersion,
                Guid.NewGuid().ToString("N")[..8],
                request.RequestId,
                request.InputFingerprint ?? "",
                request.Mode,
                false,
                "error",
                "构建超时，已重置 Worker 进程。",
                0,
                0,
                [],
                new Dictionary<string, string>());
        }
    }

    public async Task CancelRequestAsync(string targetRequestId)
    {
        if (!IsRunning) return;
        try
        {
            var payload = JsonSerializer.Serialize(new WorkerCancelRequestDto(targetRequestId), JsonOptions);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await SendAsync(ToolingProtocolConstants.WorkerCancelMethod, payload, cts.Token);
        }
        catch (Exception caughtException) when (caughtException is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) { Trace.TraceWarning("{0}", caughtException); }
    }

    public async Task StopAsync()
    {
        var proc = _process;
        _process = null;

        if (proc is { HasExited: false })
        {
            try
            {
                var env = new WorkerRequestEnvelope(
                    ToolingProtocolConstants.ProtocolVersion,
                    Guid.NewGuid().ToString("N")[..8],
                    ToolingProtocolConstants.WorkerShutdownMethod);
                await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(env, JsonOptions));
                await proc.StandardInput.FlushAsync();
            }
            catch (Exception caughtException) when (caughtException is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) { Trace.TraceWarning("{0}", caughtException); }

            try
            {
                if (!proc.WaitForExit(500))
                {
                    proc.Kill(entireProcessTree: true);
                }
            }
            catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }
        }

        if (_readCts is not null)
        {
            await _readCts.CancelAsync();
            _readCts.Dispose();
            _readCts = null;
        }

        if (_readTask is not null)
        {
            try { await _readTask.WaitAsync(TimeSpan.FromSeconds(1)); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) { Trace.TraceWarning("{0}", caughtException); }
            _readTask = null;
        }

        proc?.Dispose();
        FailAllPending(new OperationCanceledException("Worker 已停止。"));
    }

    private async Task<WorkerResponseEnvelope> SendAsync(string method, string? payloadJson, CancellationToken ct)
    {
        var proc = _process ?? throw new InvalidOperationException("Worker 尚未启动。");
        var reqId = Guid.NewGuid().ToString("N")[..12];
        var tcs = new TaskCompletionSource<WorkerResponseEnvelope>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[reqId] = tcs;

        using var reg = ct.Register(() =>
        {
            if (_pending.TryRemove(reqId, out var pending))
            {
                pending.TrySetCanceled(ct);
            }
        });

        var envelope = new WorkerRequestEnvelope(
            ToolingProtocolConstants.ProtocolVersion,
            reqId,
            method,
            payloadJson);

        var line = JsonSerializer.Serialize(envelope, JsonOptions);

        await _writeLock.WaitAsync(ct);
        try
        {
            await proc.StandardInput.WriteLineAsync(line);
            await proc.StandardInput.FlushAsync();
        }
        finally
        {
            _writeLock.Release();
        }

        return await tcs.Task;
    }

    private async Task ReadLoopAsync(StreamReader reader, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line is null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;

                var resp = JsonSerializer.Deserialize<WorkerResponseEnvelope>(line, JsonOptions);
                if (resp is not null && _pending.TryRemove(resp.RequestId, out var tcs))
                {
                    tcs.TrySetResult(resp);
                }
            }
        }
        catch (OperationCanceledException caughtException) { Trace.TraceWarning("{0}", caughtException); }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            FailAllPending(ex);
        }
    }

    private void FailAllPending(Exception ex)
    {
        foreach (var kv in _pending)
        {
            if (_pending.TryRemove(kv.Key, out var tcs))
            {
                tcs.TrySetException(ex);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _writeLock.Dispose();
    }
}
