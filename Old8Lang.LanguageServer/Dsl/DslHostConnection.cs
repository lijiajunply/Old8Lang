using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.LanguageServer.Dsl;

/// <summary>插件进程的启动方式：可执行文件与参数</summary>
public sealed record DslHostLauncher(string FileName, IReadOnlyList<string> Arguments)
{
    /// <summary>使用当前语言服务器自己的可执行文件</summary>
    public static DslHostLauncher Default { get; } = CreateDefault();

    public static DslHostLauncher ForAssembly(string assemblyPath) =>
        new("dotnet", [assemblyPath, DslHostProtocol.HostArgument]);

    private static DslHostLauncher CreateDefault()
    {
        var executable = Environment.ProcessPath ?? "dotnet";
        return Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? new DslHostLauncher(executable, [typeof(DslHostLauncher).Assembly.Location, DslHostProtocol.HostArgument])
            : new DslHostLauncher(executable, [DslHostProtocol.HostArgument]);
    }
}

/// <summary>插件进程崩溃、无响应或违反协议；进程已经结束</summary>
internal sealed class DslHostFailedException(string message) : Exception(message);

/// <summary>
/// 与一个插件进程的连接。调用方保证同一时间只有一个请求
/// </summary>
internal sealed class DslHostConnection : IDisposable
{
    private static readonly TimeSpan CancelGrace = TimeSpan.FromSeconds(1);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Process _process;
    private readonly Lock _gate = new();
    private TaskCompletionSource<DslHostResponse>? _pending;
    private int _pendingId;
    private string? _failure;
    private readonly TaskCompletionSource _killed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private DslHostConnection(Process process)
    {
        _process = process;
        _ = Task.Run(ReadAsync);

        // 必须持续读取标准错误，否则插件大量打印时会卡住。
        _ = Task.Run(() => process.StandardError.BaseStream.CopyToAsync(Stream.Null));
    }

    public int ProcessId => _process.Id;

    public bool IsAlive
    {
        get
        {
            lock (_gate)
            {
                return _failure is null;
            }
        }
    }

    public static DslHostConnection Start(DslHostLauncher launcher, string workingDirectory)
    {
        var info = new ProcessStartInfo(launcher.FileName, launcher.Arguments)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        return new DslHostConnection(Process.Start(info) ?? throw new DslHostFailedException("无法启动 DSL 插件进程"));
    }

    /// <summary>
    /// 发送请求并等待响应。取消后最多再等一秒，插件仍不返回就结束进程并抛出 <see cref="DslHostFailedException"/>
    /// </summary>
    public async Task<DslHostResponse> SendAsync(DslHostRequest request, CancellationToken token)
    {
        var completion = new TaskCompletionSource<DslHostResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_failure is { } failure)
            {
                throw new DslHostFailedException(failure);
            }

            _pending = completion;
            _pendingId = request.Id;
        }

        Write(request);
        try
        {
            return await completion.Task.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Write(new DslHostRequest(request.Id, DslHostProtocol.CancelMethod));
            try
            {
                await completion.Task.WaitAsync(CancelGrace, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                Fail("DSL 插件没有响应");
                throw new DslHostFailedException("DSL 插件没有响应");
            }

            throw;
        }
    }

    private void Write(DslHostRequest request)
    {
        try
        {
            _process.StandardInput.WriteLine(JsonSerializer.Serialize(request, ToolingProtocolConstants.JsonOptions));
            _process.StandardInput.Flush();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            Fail("DSL 插件进程已退出");
        }
    }

    private async Task ReadAsync()
    {
        try
        {
            var reader = _process.StandardOutput;
            var line = new StringBuilder();
            var buffer = new char[8192];
            int count;
            while ((count = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                var rest = buffer.AsMemory(0, count);
                int end;
                while ((end = rest.Span.IndexOf('\n')) >= 0)
                {
                    line.Append(rest[..end]);
                    Receive(line.ToString());
                    line.Clear();
                    rest = rest[(end + 1)..];
                }

                line.Append(rest);
                if (line.Length > DslHostProtocol.MaxResponseLength)
                {
                    Fail("DSL 插件返回的内容过大");
                    return;
                }
            }

            Fail("DSL 插件进程已退出");
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            Fail("DSL 插件进程已退出");
        }
        catch (JsonException)
        {
            Fail("DSL 插件进程返回了无法识别的内容");
        }
    }

    private void Receive(string line)
    {
        var response = JsonSerializer.Deserialize<DslHostResponse>(line, ToolingProtocolConstants.JsonOptions)
                       ?? throw new JsonException();
        TaskCompletionSource<DslHostResponse>? completion;
        lock (_gate)
        {
            if (response.Id != _pendingId)
            {
                return;
            }

            completion = _pending;
            _pending = null;
        }

        completion?.TrySetResult(response);
    }

    private void Fail(string reason)
    {
        TaskCompletionSource<DslHostResponse>? completion;
        lock (_gate)
        {
            if (_failure is not null)
            {
                return;
            }

            _failure = reason;
            completion = _pending;
            _pending = null;
        }

        // 先结束进程再通知等待方：它收到失败后会释放进程对象，之后就无法结束进程了。
        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or AggregateException)
        {
            // 进程已经退出
        }

        _killed.TrySetResult();
        completion?.TrySetException(new DslHostFailedException(reason));
    }

    public void Dispose()
    {
        Fail("DSL 插件进程已停止");

        // 另一个线程可能正在结束进程，等它完成后再释放。
        _ = _killed.Task.ContinueWith(_ => _process.Dispose(), CancellationToken.None,
            TaskContinuationOptions.None, TaskScheduler.Default);
    }
}
