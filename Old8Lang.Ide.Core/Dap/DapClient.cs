using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Core.Dap;

/// <summary>
/// 原生 Debug Adapter Protocol (DAP) 客户端，支持本地 stdio（<c>Old8Lang.App --dap</c>）与远程 TCP Attach。
/// 严格保证 <c>authToken</c> 绝不写入日志或追踪输出。
/// </summary>
public sealed class DapClient(ToolPathsResolver pathsResolver) : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = ToolingProtocolConstants.JsonOptions;

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private Process? _process;
    private TcpClient? _tcpClient;
    private Stream? _inputStream;
    private Stream? _outputStream;
    private CancellationTokenSource? _readCts;
    private Task? _readTask;
    private int _seq;
    private long _connectionGeneration;

    public bool IsConnected => (_process is { HasExited: false }) || (_tcpClient is { Connected: true });
    public long ConnectionGeneration => Interlocked.Read(ref _connectionGeneration);
    public DapCapabilities? Capabilities { get; private set; }
    public IReadOnlyList<DapPathMapping> PathMappings { get; set; } = [];

    public event Action? Initialized;
    public event Action<DapStoppedEvent>? Stopped;
    public event Action<int>? Continued;
    public event Action<DapOutputEvent>? OutputReceived;
    public event Action? Terminated;
    public event Action<string>? ProtocolLog;

    public async Task<DapCapabilities> ConnectStdioAsync(
        string? workingDirectory = null,
        IReadOnlyDictionary<string, string>? environmentVariables = null,
        CancellationToken ct = default)
    {
        await DisconnectAsync();
        var generation = Interlocked.Increment(ref _connectionGeneration);

        var psi = pathsResolver.CreateCliStartInfo(["--dap"], workingDirectory);
        if (environmentVariables is not null)
        {
            foreach (var (key, value) in environmentVariables)
            {
                psi.Environment[key] = value;
            }
        }

        var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 Old8Lang DAP 调试适配器进程。");
        _process = process;
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) =>
        {
            if (generation != ConnectionGeneration) return;
            FailAllPending(new IOException("DAP 进程已退出。"));
            Terminated?.Invoke();
        };

        _ = Task.Run(async () =>
        {
            try
            {
                while (!process.HasExited && generation == ConnectionGeneration)
                {
                    var line = await process.StandardError.ReadLineAsync();
                    if (line is null) break;
                    if (generation == ConnectionGeneration)
                        OutputReceived?.Invoke(new DapOutputEvent("stderr", line + "\n"));
                }
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or JsonException or SocketException or HttpRequestException or InvalidOperationException or ArgumentException) { Trace.TraceWarning("{0}", caughtException); }
        });

        _inputStream = _process.StandardInput.BaseStream;
        _outputStream = _process.StandardOutput.BaseStream;
        StartReadLoop(_outputStream, generation);

        return await InitializeAsync(ct);
    }

    public async Task<DapCapabilities> ConnectTcpAsync(string host, int port, IReadOnlyList<DapPathMapping>? pathMappings = null, CancellationToken ct = default)
    {
        await DisconnectAsync();
        var generation = Interlocked.Increment(ref _connectionGeneration);
        PathMappings = pathMappings ?? [];

        _tcpClient = new TcpClient { NoDelay = true };
        await _tcpClient.ConnectAsync(host, port, ct);
        var stream = _tcpClient.GetStream();
        _inputStream = stream;
        _outputStream = stream;
        StartReadLoop(stream, generation);

        return await InitializeAsync(ct);
    }

    private async Task<DapCapabilities> InitializeAsync(CancellationToken ct)
    {
        var body = await SendRequestAsync("initialize", new
        {
            clientID = "old8lang-avalonia-ide",
            clientName = "Old8Lang Avalonia IDE",
            adapterID = "old8lang",
            pathFormat = "path",
            linesStartAt1 = true,
            columnsStartAt1 = true,
            supportsVariableType = true,
            supportsRunInTerminalRequest = false
        }, ct);

        var filters = new List<DapExceptionFilter>();
        if (body.ValueKind == JsonValueKind.Object &&
            body.TryGetProperty("exceptionBreakpointFilters", out var filtersEl) &&
            filtersEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in filtersEl.EnumerateArray())
            {
                filters.Add(new DapExceptionFilter(
                    f.TryGetProperty("filter", out var fid) ? fid.GetString() ?? "" : "",
                    f.TryGetProperty("label", out var lbl) ? lbl.GetString() ?? "" : "",
                    f.TryGetProperty("default", out var def) && def.ValueKind == JsonValueKind.True));
            }
        }

        Capabilities = new DapCapabilities(
            GetBool(body, "supportsConfigurationDoneRequest"),
            GetBool(body, "supportsFunctionBreakpoints"),
            GetBool(body, "supportsConditionalBreakpoints"),
            GetBool(body, "supportsHitConditionalBreakpoints"),
            GetBool(body, "supportsLogPoints"),
            GetBool(body, "supportsEvaluateForHovers"),
            GetBool(body, "supportsExceptionInfoRequest"),
            GetBool(body, "supportsDisassembleRequest"),
            GetBool(body, "supportsTerminateRequest"),
            filters);

        return Capabilities;
    }

    public Task LaunchAsync(
        string programPath,
        string mode = "vm",
        bool stopOnEntry = false,
        bool noDebug = false,
        string? cwd = null,
        IReadOnlyList<string>? args = null,
        IReadOnlyList<string>? preprocessorSymbols = null,
        CancellationToken ct = default,
        IReadOnlyList<string>? testFilter = null,
        string? testEvents = null,
        string? testRunId = null)
        => SendRequestAsync("launch", new
        {
            program = programPath,
            mode,
            stopOnEntry,
            noDebug,
            cwd = cwd ?? Path.GetDirectoryName(Path.GetFullPath(programPath)),
            args = args ?? [],
            preprocessorSymbols = preprocessorSymbols ?? [],
            testFilter = testFilter ?? [],
            testEvents,
            testRunId
        }, ct);

    public Task AttachAsync(
        string? programPath,
        string? authToken,
        bool stopOnEntry = false,
        CancellationToken ct = default)
        => SendRequestAsync("attach", new
        {
            program = programPath,
            authToken, // 绝不记录到任何日志中
            stopOnEntry
        }, ct, redactLog: true);

    public Task ConfigurationDoneAsync(CancellationToken ct = default)
        => SendRequestAsync("configurationDone", new { }, ct);

    public async Task<IReadOnlyList<DapBreakpointResult>> SetBreakpointsAsync(
        string localFilePath,
        IReadOnlyList<DapSourceBreakpoint> breakpoints,
        CancellationToken ct = default)
    {
        var remotePath = MapLocalToRemote(localFilePath);
        var body = await SendRequestAsync("setBreakpoints", new
        {
            source = new { path = remotePath, name = Path.GetFileName(remotePath) },
            breakpoints = breakpoints.Select(b => new
            {
                line = b.Line,
                condition = b.Condition,
                hitCondition = b.HitCondition,
                logMessage = b.LogMessage
            }).ToArray()
        }, ct);

        var results = new List<DapBreakpointResult>();
        if (body.ValueKind == JsonValueKind.Object &&
            body.TryGetProperty("breakpoints", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var bp in arr.EnumerateArray())
            {
                results.Add(new DapBreakpointResult(
                    bp.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number ? id.GetInt32() : null,
                    bp.TryGetProperty("verified", out var v) && v.ValueKind == JsonValueKind.True,
                    bp.TryGetProperty("line", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : null,
                    bp.TryGetProperty("message", out var m) ? m.GetString() : null));
            }
        }

        return results;
    }

    public async Task<IReadOnlyList<DapBreakpointResult>> SetFunctionBreakpointsAsync(
        IReadOnlyList<string> functionNames,
        CancellationToken ct = default)
    {
        var body = await SendRequestAsync("setFunctionBreakpoints", new
        {
            breakpoints = functionNames.Select(n => new { name = n }).ToArray()
        }, ct);

        var results = new List<DapBreakpointResult>();
        if (body.ValueKind == JsonValueKind.Object &&
            body.TryGetProperty("breakpoints", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var bp in arr.EnumerateArray())
            {
                results.Add(new DapBreakpointResult(
                    bp.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number ? id.GetInt32() : null,
                    bp.TryGetProperty("verified", out var v) && v.ValueKind == JsonValueKind.True,
                    bp.TryGetProperty("line", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : null,
                    bp.TryGetProperty("message", out var m) ? m.GetString() : null));
            }
        }

        return results;
    }

    public Task SetExceptionBreakpointsAsync(IReadOnlyList<string> filters, CancellationToken ct = default)
        => SendRequestAsync("setExceptionBreakpoints", new { filters }, ct);

    public Task ContinueAsync(int threadId = 1, CancellationToken ct = default)
        => SendRequestAsync("continue", new { threadId }, ct);

    public Task PauseAsync(int threadId = 1, CancellationToken ct = default)
        => SendRequestAsync("pause", new { threadId }, ct);

    public Task StepOverAsync(int threadId = 1, CancellationToken ct = default)
        => SendRequestAsync("next", new { threadId }, ct);

    public Task StepInAsync(int threadId = 1, CancellationToken ct = default)
        => SendRequestAsync("stepIn", new { threadId }, ct);

    public Task StepOutAsync(int threadId = 1, CancellationToken ct = default)
        => SendRequestAsync("stepOut", new { threadId }, ct);

    public async Task<IReadOnlyList<DapThread>> GetThreadsAsync(CancellationToken ct = default)
    {
        var body = await SendRequestAsync("threads", new { }, ct);
        var list = new List<DapThread>();
        if (body.ValueKind == JsonValueKind.Object &&
            body.TryGetProperty("threads", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in arr.EnumerateArray())
            {
                list.Add(new DapThread(
                    t.TryGetProperty("id", out var id) ? id.GetInt32() : 1,
                    t.TryGetProperty("name", out var n) ? n.GetString() ?? "main" : "main"));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<DapStackFrame>> GetStackTraceAsync(int threadId = 1, int startFrame = 0, int levels = 50, CancellationToken ct = default)
    {
        var body = await SendRequestAsync("stackTrace", new { threadId, startFrame, levels }, ct);
        var list = new List<DapStackFrame>();
        if (body.ValueKind == JsonValueKind.Object &&
            body.TryGetProperty("stackFrames", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in arr.EnumerateArray())
            {
                string? sourcePath = null;
                string? sourceName = null;
                int sourceRef = 0;
                if (f.TryGetProperty("source", out var src) && src.ValueKind == JsonValueKind.Object)
                {
                    sourcePath = src.TryGetProperty("path", out var sp) ? MapRemoteToLocal(sp.GetString()) : null;
                    sourceName = src.TryGetProperty("name", out var sn) ? sn.GetString() : null;
                    sourceRef = src.TryGetProperty("sourceReference", out var sr) && sr.ValueKind == JsonValueKind.Number
                        ? sr.GetInt32() : 0;
                }

                list.Add(new DapStackFrame(
                    f.TryGetProperty("id", out var id) ? id.GetInt32() : 0,
                    f.TryGetProperty("name", out var name) ? name.GetString() ?? "<frame>" : "<frame>",
                    sourcePath,
                    sourceName,
                    sourceRef,
                    f.TryGetProperty("line", out var line) && line.ValueKind == JsonValueKind.Number ? line.GetInt32() : 0,
                    f.TryGetProperty("column", out var col) && col.ValueKind == JsonValueKind.Number ? col.GetInt32() : 0,
                    f.TryGetProperty("instructionPointerReference", out var ipr) ? ipr.GetString() : null));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<DapScope>> GetScopesAsync(int frameId, CancellationToken ct = default)
    {
        var body = await SendRequestAsync("scopes", new { frameId }, ct);
        var list = new List<DapScope>();
        if (body.ValueKind == JsonValueKind.Object &&
            body.TryGetProperty("scopes", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in arr.EnumerateArray())
            {
                list.Add(new DapScope(
                    s.TryGetProperty("name", out var n) ? n.GetString() ?? "Scope" : "Scope",
                    s.TryGetProperty("variablesReference", out var vr) ? vr.GetInt32() : 0,
                    s.TryGetProperty("expensive", out var exp) && exp.ValueKind == JsonValueKind.True));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<DapVariable>> GetVariablesAsync(int variablesReference, CancellationToken ct = default)
    {
        if (variablesReference <= 0) return [];
        var body = await SendRequestAsync("variables", new { variablesReference }, ct);
        var list = new List<DapVariable>();
        if (body.ValueKind == JsonValueKind.Object &&
            body.TryGetProperty("variables", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var v in arr.EnumerateArray())
            {
                list.Add(new DapVariable(
                    v.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                    v.TryGetProperty("value", out var val) ? val.GetString() ?? "" : "",
                    v.TryGetProperty("type", out var t) ? t.GetString() : null,
                    v.TryGetProperty("variablesReference", out var vr) && vr.ValueKind == JsonValueKind.Number ? vr.GetInt32() : 0));
            }
        }

        return list;
    }

    public async Task<DapEvaluateResult> EvaluateAsync(string expression, int? frameId = null, string context = "watch", CancellationToken ct = default)
    {
        var body = await SendRequestAsync("evaluate", new { expression, frameId, context }, ct);
        return new DapEvaluateResult(
            body.ValueKind == JsonValueKind.Object && body.TryGetProperty("result", out var r) ? r.GetString() ?? "" : "",
            body.ValueKind == JsonValueKind.Object && body.TryGetProperty("type", out var t) ? t.GetString() : null,
            body.ValueKind == JsonValueKind.Object && body.TryGetProperty("variablesReference", out var vr) && vr.ValueKind == JsonValueKind.Number ? vr.GetInt32() : 0);
    }

    public async Task<DapExceptionInfo?> GetExceptionInfoAsync(int threadId = 1, CancellationToken ct = default)
    {
        var body = await SendRequestAsync("exceptionInfo", new { threadId }, ct);
        if (body.ValueKind != JsonValueKind.Object) return null;
        return new DapExceptionInfo(
            body.TryGetProperty("exceptionId", out var id) ? id.GetString() ?? "Exception" : "Exception",
            body.TryGetProperty("description", out var desc) ? desc.GetString() : null,
            body.TryGetProperty("breakMode", out var mode) ? mode.GetString() ?? "always" : "always");
    }

    public async Task<IReadOnlyList<DapDisassembledInstruction>> DisassembleAsync(
        string memoryReference, int instructionCount = 64, int instructionOffset = 0, CancellationToken ct = default)
    {
        var body = await SendRequestAsync("disassemble", new
        {
            memoryReference,
            instructionOffset,
            instructionCount
        }, ct);

        var list = new List<DapDisassembledInstruction>();
        if (body.ValueKind == JsonValueKind.Object &&
            body.TryGetProperty("instructions", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var inst in arr.EnumerateArray())
            {
                string? srcPath = null;
                if (inst.TryGetProperty("location", out var loc) && loc.ValueKind == JsonValueKind.Object &&
                    loc.TryGetProperty("path", out var lp))
                {
                    srcPath = MapRemoteToLocal(lp.GetString());
                }

                string address = inst.TryGetProperty("address", out var a)
                    ? a.ValueKind switch
                    {
                        JsonValueKind.String => a.GetString() ?? "",
                        JsonValueKind.Number => a.GetRawText(),
                        _ => ""
                    }
                    : "";
                list.Add(new DapDisassembledInstruction(
                    address,
                    inst.TryGetProperty("instruction", out var i) ? i.GetString() ?? "" : "",
                    inst.TryGetProperty("line", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : null,
                    srcPath));
            }
        }

        return list;
    }

    public async Task<string?> FetchSourceAsync(int sourceReference, CancellationToken ct = default)
    {
        if (sourceReference <= 0) return null;
        var body = await SendRequestAsync("source", new { sourceReference }, ct);
        return body.ValueKind == JsonValueKind.Object && body.TryGetProperty("content", out var c)
            ? c.GetString()
            : null;
    }

    public async Task DisconnectAsync(bool terminateDebuggee = true)
    {
        if (IsConnected)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await SendRequestAsync("disconnect", new { restart = false, terminateDebuggee }, cts.Token);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or JsonException or SocketException or HttpRequestException or InvalidOperationException or ArgumentException) { Trace.TraceWarning("{0}", caughtException); }
        }

        Interlocked.Increment(ref _connectionGeneration);
        if (_readCts is not null)
        {
            await _readCts.CancelAsync();
            _readCts.Dispose();
            _readCts = null;
        }

        if (_readTask is not null)
        {
            try { await _readTask.WaitAsync(TimeSpan.FromSeconds(1)); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or JsonException or SocketException or HttpRequestException or InvalidOperationException or ArgumentException) { Trace.TraceWarning("{0}", caughtException); }
            _readTask = null;
        }

        if (_tcpClient is not null)
        {
            try { _tcpClient.Close(); } catch (Exception caughtException) when (caughtException is IOException or ObjectDisposedException or OperationCanceledException or SocketException or System.Net.WebSockets.WebSocketException or System.Net.HttpListenerException or InvalidOperationException) { Trace.TraceWarning("{0}", caughtException); }
            _tcpClient.Dispose();
            _tcpClient = null;
        }

        if (_process is not null)
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }

            _process.Dispose();
            _process = null;
        }

        _inputStream = null;
        _outputStream = null;
        Capabilities = null;
        FailAllPending(new OperationCanceledException("DAP 连接已断开。"));
    }

    public string MapLocalToRemote(string localPath)
    {
        foreach (var m in PathMappings)
        {
            if (!string.IsNullOrWhiteSpace(m.LocalRoot) &&
                localPath.StartsWith(m.LocalRoot, StringComparison.OrdinalIgnoreCase))
            {
                var rel = localPath[m.LocalRoot.Length..].TrimStart('/', '\\');
                return m.RemoteRoot.TrimEnd('/', '\\') + "/" + rel.Replace('\\', '/');
            }
        }

        return localPath;
    }

    public string? MapRemoteToLocal(string? remotePath)
    {
        if (string.IsNullOrWhiteSpace(remotePath)) return remotePath;
        foreach (var m in PathMappings)
        {
            if (!string.IsNullOrWhiteSpace(m.RemoteRoot) &&
                remotePath.StartsWith(m.RemoteRoot, StringComparison.OrdinalIgnoreCase))
            {
                var rel = remotePath[m.RemoteRoot.Length..].TrimStart('/', '\\');
                return Path.Combine(m.LocalRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            }
        }

        return remotePath;
    }

    private void StartReadLoop(Stream stream, long generation)
    {
        _readCts = new CancellationTokenSource();
        var token = _readCts.Token;
        _readTask = Task.Run(() => ReadLoopAsync(stream, generation, token));
    }

    private async Task<JsonElement> SendRequestAsync(string command, object? arguments, CancellationToken ct, bool redactLog = false)
    {
        var stream = _inputStream ?? throw new InvalidOperationException("DAP 未连接。");
        var seq = Interlocked.Increment(ref _seq);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[seq] = tcs;

        using var reg = ct.Register(() =>
        {
            if (_pending.TryRemove(seq, out var pending))
            {
                pending.TrySetCanceled(ct);
            }
        });

        var json = JsonSerializer.Serialize(new
        {
            seq,
            type = "request",
            command,
            arguments
        }, JsonOptions);

        ProtocolLog?.Invoke(redactLog ? $"[DAP ->] {command} (#{seq}) <redacted>" : $"[DAP ->] {command} (#{seq})");

        var bodyBytes = Encoding.UTF8.GetBytes(json);
        var headerBytes = Encoding.ASCII.GetBytes($"Content-Length: {bodyBytes.Length}\r\n\r\n");

        await _writeLock.WaitAsync(ct);
        try
        {
            await stream.WriteAsync(headerBytes, ct);
            await stream.WriteAsync(bodyBytes, ct);
            await stream.FlushAsync(ct);
        }
        finally
        {
            _writeLock.Release();
        }

        return await tcs.Task;
    }

    private async Task ReadLoopAsync(Stream stream, long generation, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var contentLength = await ReadHeadersAsync(stream, ct);
                if (contentLength <= 0) break;

                var buffer = new byte[contentLength];
                int read = 0;
                while (read < contentLength)
                {
                    var n = await stream.ReadAsync(buffer.AsMemory(read, contentLength - read), ct);
                    if (n == 0) return;
                    read += n;
                }

                using var doc = JsonDocument.Parse(buffer);
                if (generation != ConnectionGeneration) return;
                HandleMessage(doc.RootElement);
            }
        }
        catch (OperationCanceledException caughtException) { Trace.TraceWarning("{0}", caughtException); }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            if (generation == ConnectionGeneration)
            {
                ProtocolLog?.Invoke($"[DAP error] {ex.Message}");
                Terminated?.Invoke();
            }
        }
    }

    private void HandleMessage(JsonElement root)
    {
        var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
        if (type == "response")
        {
            var reqSeq = root.TryGetProperty("request_seq", out var rs) ? rs.GetInt32() : -1;
            if (_pending.TryRemove(reqSeq, out var tcs))
            {
                var success = root.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
                if (!success)
                {
                    var msg = root.TryGetProperty("message", out var m) ? m.GetString() : "DAP 请求失败";
                    tcs.TrySetException(new InvalidOperationException(msg));
                }
                else if (root.TryGetProperty("body", out var body))
                {
                    tcs.TrySetResult(body.Clone());
                }
                else
                {
                    tcs.TrySetResult(default);
                }
            }
        }
        else if (type == "event")
        {
            var eventName = root.TryGetProperty("event", out var ev) ? ev.GetString() : null;
            root.TryGetProperty("body", out var body);
            ProtocolLog?.Invoke($"[DAP <-] event:{eventName}");

            switch (eventName)
            {
                case "initialized":
                    Initialized?.Invoke();
                    break;
                case "stopped":
                    Stopped?.Invoke(new DapStoppedEvent(
                        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("reason", out var r) ? r.GetString() ?? "pause" : "pause",
                        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("threadId", out var tid) && tid.ValueKind == JsonValueKind.Number ? tid.GetInt32() : 1,
                        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("description", out var desc) ? desc.GetString() : null,
                        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("text", out var txt) ? txt.GetString() : null));
                    break;
                case "continued":
                    Continued?.Invoke(body.ValueKind == JsonValueKind.Object && body.TryGetProperty("threadId", out var ctid) && ctid.ValueKind == JsonValueKind.Number ? ctid.GetInt32() : 1);
                    break;
                case "output":
                    OutputReceived?.Invoke(new DapOutputEvent(
                        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("category", out var cat) ? cat.GetString() ?? "console" : "console",
                        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("output", out var outTxt) ? outTxt.GetString() ?? "" : ""));
                    break;
                case "terminated":
                case "exited":
                    Terminated?.Invoke();
                    break;
            }
        }
    }

    private static async Task<int> ReadHeadersAsync(Stream stream, CancellationToken ct)
    {
        var headerBytes = new List<byte>(128);
        var one = new byte[1];
        int length = -1;
        while (true)
        {
            var n = await stream.ReadAsync(one, ct);
            if (n == 0) return -1;
            headerBytes.Add(one[0]);
            int c = headerBytes.Count;
            if (c >= 4 && headerBytes[c - 4] == '\r' && headerBytes[c - 3] == '\n' &&
                headerBytes[c - 2] == '\r' && headerBytes[c - 1] == '\n')
            {
                var header = Encoding.ASCII.GetString([.. headerBytes]);
                foreach (var line in header.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
                {
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(line["Content-Length:".Length..].Trim(), out var parsed))
                    {
                        length = parsed;
                    }
                }

                return length;
            }
        }
    }

    private static bool GetBool(JsonElement obj, string prop)
        => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.True;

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
        await DisconnectAsync();
        _writeLock.Dispose();
    }
}
