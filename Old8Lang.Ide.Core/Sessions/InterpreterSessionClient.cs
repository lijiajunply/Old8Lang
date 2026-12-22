using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace Old8Lang.Ide.Core.Sessions;

/// <summary>持久解释会话进程的客户端；按需启动，逐条发送 JSON lines 请求并等待结果。</summary>
public sealed class InterpreterSessionClient : IDisposable
{
    private readonly ToolPathsResolver _pathsResolver;
    private readonly string _workingDirectory;
    private readonly IReadOnlyDictionary<string, string>? _environment;
    private readonly Action<SessionEventDto> _onOutput;
    private readonly Action<string> _onStderr;
    private readonly Func<string?, string?> _onInput;
    private readonly Action<string, bool> _onExit;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<SessionEventDto>> _pending = new();
    private readonly object _gate = new();
    private Process? _process;
    private int _nextId;
    private bool _expectedExit;
    private bool _disposed;
    private volatile bool _executing;

    public InterpreterSessionClient(
        ToolPathsResolver pathsResolver,
        string workingDirectory,
        IReadOnlyDictionary<string, string>? environment,
        Action<SessionEventDto> onOutput,
        Action<string> onStderr,
        Func<string?, string?> onInput,
        Action<string, bool> onExit)
    {
        _pathsResolver = pathsResolver;
        _workingDirectory = workingDirectory;
        _environment = environment;
        _onOutput = onOutput;
        _onStderr = onStderr;
        _onInput = onInput;
        _onExit = onExit;
    }

    public bool IsExecuting => _executing;

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _process is { HasExited: false };
            }
        }
    }

    private void EnsureStarted()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(InterpreterSessionClient));
            }

            if (_process is { HasExited: false })
            {
                return;
            }

            var psi = _pathsResolver.CreateCliStartInfo(["session"], _workingDirectory);
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            if (_environment is not null)
            {
                foreach (var (key, value) in _environment)
                {
                    psi.Environment[key] = value;
                }
            }

            _expectedExit = false;
            var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 Old8Lang 解释会话进程。");
            _process = process;
            process.OutputDataReceived += (_, args) =>
            {
                if (args.Data is { } line)
                {
                    HandleStdoutLine(line);
                }
            };
            process.ErrorDataReceived += (_, args) =>
            {
                if (args.Data is { } line)
                {
                    _onStderr(line);
                }
            };
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) =>
            {
                var expected = _expectedExit;
                var reason = $"解释会话进程已退出（code={(process.HasExited ? process.ExitCode : -1)}）";
                failPending(reason);
                _onExit(reason, expected);
            };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
    }

    private void HandleStdoutLine(string line)
    {
        var parsed = SessionProtocol.ParseEventLine(line);
        if (parsed is null)
        {
            return;
        }

        if (parsed.Kind == "result" && parsed.Id is { } id && _pending.TryRemove(id, out var completion))
        {
            completion.TrySetResult(parsed);
            return;
        }

        if (parsed.Kind == "input")
        {
            var data = _onInput(parsed.Prompt);
            Write(new { id = parsed.Id ?? string.Empty, type = "stdin", data = data ?? string.Empty });
            return;
        }

        _onOutput(parsed);
    }

    private async Task<SessionEventDto> RequestAsync(object request, string id)
    {
        EnsureStarted();
        var completion = new TaskCompletionSource<SessionEventDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;
        try
        {
            Write(request);
        }
        catch
        {
            _pending.TryRemove(id, out _);
            throw;
        }

        return await completion.Task;
    }

    public async Task<SessionEventDto> ExecuteAsync(string code, string? source, int lineOffset)
    {
        var id = $"exec-{Interlocked.Increment(ref _nextId)}";
        _executing = true;
        try
        {
            return await RequestAsync(new { id, type = "execute", code, source = source ?? string.Empty, lineOffset }, id);
        }
        finally
        {
            _executing = false;
        }
    }

    public Task<SessionEventDto> CancelAsync()
    {
        var id = $"cancel-{Interlocked.Increment(ref _nextId)}";
        return RequestAsync(new { id, type = "cancel" }, id);
    }

    public Task<SessionEventDto> ResetAsync()
    {
        var id = $"reset-{Interlocked.Increment(ref _nextId)}";
        return RequestAsync(new { id, type = "reset" }, id);
    }

    private void Write(object request)
    {
        Process? process;
        lock (_gate)
        {
            process = _process;
        }

        if (process is null)
        {
            throw new InvalidOperationException("解释会话进程未启动。");
        }

        lock (_gate)
        {
            process.StandardInput.WriteLine(JsonSerializer.Serialize(request));
            process.StandardInput.Flush();
        }
    }

    private void failPending(string reason)
    {
        foreach (var key in _pending.Keys.ToArray())
        {
            if (_pending.TryRemove(key, out var completion))
            {
                completion.TrySetException(new InvalidOperationException(reason));
            }
        }
    }

    public void Dispose()
    {
        Process? process;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _expectedExit = true;
            process = _process;
            _process = null;
        }

        failPending("解释会话已停止。");
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.StandardInput.WriteLine(JsonSerializer.Serialize(new { id = "exit", type = "exit" }));
                process.StandardInput.Flush();
            }
        }
        catch (Exception caughtException) when (caughtException is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            // 忽略写入失败
        }

        try
        {
            // 先等待会话按 exit 协议优雅退出，再兜底终止，避免丢弃进程退出通知。
            if (!process.HasExited)
            {
                process.WaitForExit(500);
            }
        }
        catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) {
            // 忽略等待失败
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(1000);
            }
        }
        catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) {
            // 忽略已退出
        }
        finally
        {
            process.Dispose();
        }
    }
}
