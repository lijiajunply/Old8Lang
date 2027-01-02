using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Old8Lang.Bytecode.Debugger;
using Old8Lang.Debugging;
using Old8Lang.Interpreter.Dap;
using Old8Lang.ModuleSystem.StandardLibrary;

namespace Old8Lang.Hosting.Debugging;

/// <summary>
/// 通用 Debug Adapter Protocol (DAP) 服务端协议壳：负责 <c>Content-Length</c> 帧循环、
/// 能力声明、鉴权、路径映射、按 <c>mode</c> 路由到 VM 或解释器会话后端，以及事件/响应输出。
/// </summary>
public sealed class DapServer : IDisposable, IDapProtocolSink
{
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly StandardLibraryCatalog _standardLibraries;
    private readonly Lock _writeLock = new();
    private readonly string? _expectedAuthToken;
    private readonly string? _defaultProgramPath;

    private int _nextSeq = 1;
    private bool _disposed;
    private volatile bool _sessionEnded;
    private IDapSessionBackend? _backend;
    private readonly List<(string Command, JsonObject? Args)> _pendingBreakpointRequests = [];

    public DapServer(
        Stream input,
        Stream output,
        StandardLibraryCatalog? standardLibraries = null,
        string? authToken = null,
        string? defaultProgramPath = null)
    {
        _input = input ?? throw new ArgumentNullException(nameof(input));
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _standardLibraries = standardLibraries ?? StandardLibraryRegistry.DefaultCatalog;
        _expectedAuthToken = string.IsNullOrWhiteSpace(authToken) ? null : authToken;
        _defaultProgramPath = string.IsNullOrWhiteSpace(defaultProgramPath) ? null : defaultProgramPath;
    }

    /// <summary>主消息循环：读取 DAP 请求并派发处理，直至收到 disconnect 或输入流关闭。</summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested && !_sessionEnded)
        {
            var rawJson = await ReadMessageAsync(cancellationToken).ConfigureAwait(false);
            if (rawJson == null)
            {
                break;
            }

            JsonNode? node;
            try
            {
                node = JsonNode.Parse(rawJson);
            }
            catch (Exception caughtException) when (caughtException is System.Text.Json.JsonException or IOException
                                                          or NotSupportedException or ArgumentException
                                                          or InvalidOperationException)
            {
                continue;
            }

            if (node is not JsonObject message)
            {
                continue;
            }

            var type = message["type"]?.GetValue<string>();
            if (type != "request")
            {
                continue;
            }

            var seq = message["seq"]?.GetValue<int>() ?? 0;
            var command = message["command"]?.GetValue<string>() ?? string.Empty;
            var arguments = message["arguments"] as JsonObject;

            HandleRequest(seq, command, arguments);
        }

        StopBackend();
    }

    /// <summary>向客户端发送 DAP <c>output</c> 事件（线程安全）。</summary>
    public void SendOutputEvent(string category, string text)
    {
        if (string.IsNullOrEmpty(text) || _disposed)
        {
            return;
        }

        SendEvent("output", new JsonObject
        {
            ["category"] = category,
            ["output"] = text
        });
    }

    /// <inheritdoc />
    public void SendSuccessResponse(int requestSeq, string command, JsonObject body)
    {
        var response = new JsonObject
        {
            ["seq"] = Interlocked.Increment(ref _nextSeq),
            ["type"] = "response",
            ["request_seq"] = requestSeq,
            ["success"] = true,
            ["command"] = command,
            ["body"] = body
        };
        WriteMessage(response);
    }

    /// <inheritdoc />
    public void SendErrorResponse(int requestSeq, string command, string message)
    {
        var response = new JsonObject
        {
            ["seq"] = Interlocked.Increment(ref _nextSeq),
            ["type"] = "response",
            ["request_seq"] = requestSeq,
            ["success"] = false,
            ["command"] = command,
            ["message"] = message
        };
        WriteMessage(response);
    }

    /// <inheritdoc />
    public void SendEvent(string eventName, JsonObject body)
    {
        var evt = new JsonObject
        {
            ["seq"] = Interlocked.Increment(ref _nextSeq),
            ["type"] = "event",
            ["event"] = eventName,
            ["body"] = body
        };
        WriteMessage(evt);
    }

    private void HandleRequest(int requestSeq, string command, JsonObject? args)
    {
        try
        {
            switch (command)
            {
                case "initialize":
                    HandleInitialize(requestSeq);
                    break;
                case "launch":
                    StartDebugSession(requestSeq, "launch", args);
                    break;
                case "attach":
                    StartDebugSession(requestSeq, "attach", args);
                    break;
                case "terminate":
                    StopBackend();
                    SendSuccessResponse(requestSeq, command, new JsonObject());
                    break;
                case "disconnect":
                    _sessionEnded = true;
                    StopBackend();
                    SendSuccessResponse(requestSeq, command, new JsonObject());
                    break;
                default:
                    var backend = _backend;
                    if (backend is null)
                    {
                        if (command is "setBreakpoints" or "setFunctionBreakpoints" or "setExceptionBreakpoints")
                        {
                            lock (_pendingBreakpointRequests)
                            {
                                _pendingBreakpointRequests.Add((command, args?.DeepClone() as JsonObject));
                            }

                            SendSuccessResponse(requestSeq, command, CreatePendingBreakpointResponse(command, args));
                            break;
                        }

                        SendErrorResponse(requestSeq, command, "调试会话尚未启动：请先发送 launch 或 attach 请求。");
                        break;
                    }

                    backend.HandleRequest(requestSeq, command, args);
                    break;
            }
        }
        // DAP 线程/请求隔离边界：语言运行时或处理器可抛任意非致命异常，必须转成协议错误事件而不是终止进程。
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            SendErrorResponse(requestSeq, command, ex.Message);
        }
    }

    private void HandleInitialize(int requestSeq)
    {
        var capabilities = new JsonObject
        {
            ["supportsConfigurationDoneRequest"] = true,
            ["supportsFunctionBreakpoints"] = true,
            ["supportsConditionalBreakpoints"] = true,
            ["supportsEvaluateForHovers"] = true,
            ["supportsHitConditionalBreakpoints"] = true,
            ["supportsLogPoints"] = true,
            ["supportsTerminateRequest"] = true,
            ["supportsExceptionInfoRequest"] = true,
            ["exceptionBreakpointFilters"] = new JsonArray
            {
                new JsonObject
                {
                    ["filter"] = "uncaught",
                    ["label"] = "Uncaught Exceptions",
                    ["default"] = true,
                    ["description"] = "在不会被任何 catch 捕获的 throw 处暂停"
                },
                new JsonObject
                {
                    ["filter"] = "caught",
                    ["label"] = "Caught Exceptions",
                    ["default"] = false,
                    ["description"] = "在所有 throw 处暂停（含会被 catch 捕获的）"
                }
            },
            ["supportsDisassembleRequest"] = true,
            ["supportsInstructionBreakpoints"] = false,
            ["supportsDelayedStackTraceLoading"] = true,
            ["supportsStepBack"] = false,
            ["supportsRestartRequest"] = false,
            ["supportsSingleThreadExecutionRequests"] = false
        };

        SendSuccessResponse(requestSeq, "initialize", capabilities);
        SendEvent("initialized", new JsonObject());
    }

    private void StartDebugSession(int requestSeq, string command, JsonObject? args)
    {
        if (!CheckAuthToken(requestSeq, command, args))
        {
            return;
        }

        var pathMapper = ParsePathMappings(args);
        var program = args?["program"]?.GetValue<string>() ?? _defaultProgramPath;
        if (string.IsNullOrWhiteSpace(program))
        {
            SendErrorResponse(requestSeq, command,
                $"{command} 请求缺少必需的 program 字段（也可在 --dap 命令行用 --program 指定）。");
            return;
        }

        program = pathMapper.MapClientToServer(program);
        var cwd = args?["cwd"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(cwd))
        {
            cwd = pathMapper.MapClientToServer(cwd);
        }

        var fullProgramPath = Path.IsPathRooted(program)
            ? Path.GetFullPath(program)
            : Path.GetFullPath(Path.Combine(
                string.IsNullOrWhiteSpace(cwd) ? Directory.GetCurrentDirectory() : cwd, program));

        if (!File.Exists(fullProgramPath))
        {
            SendErrorResponse(requestSeq, command, $"找不到要调试的 Old8Lang 源文件: {fullProgramPath}");
            return;
        }

        var workingDirectory = !string.IsNullOrWhiteSpace(cwd) && Directory.Exists(cwd)
            ? Path.GetFullPath(cwd)
            : Path.GetDirectoryName(fullProgramPath) ?? Directory.GetCurrentDirectory();
        var mode = (args?["mode"]?.GetValue<string>() ?? "vm").Trim().ToLowerInvariant();
        var options = new DapLaunchOptions
        {
            ProgramPath = fullProgramPath,
            WorkingDirectory = workingDirectory,
            StopOnEntry = args?["stopOnEntry"]?.GetValue<bool>() ?? false,
            NoDebug = args?["noDebug"]?.GetValue<bool>() ?? false,
            Mode = mode,
            PathMapper = pathMapper,
            StandardLibraries = _standardLibraries,
            RawArguments = args
        };

        var previous = Interlocked.Exchange(ref _backend, null);
        previous?.Dispose();

        IDapSessionBackend backend = mode == "interpreter"
            ? new InterpreterDapSessionBackend()
            : new VmDapSessionBackend(_standardLibraries);
        try
        {
            backend.Launch(options, this);
            if (backend is DapSessionBackendBase baseBackend)
            {
                List<(string Command, JsonObject? Args)> pending;
                lock (_pendingBreakpointRequests)
                {
                    pending = [.. _pendingBreakpointRequests];
                    _pendingBreakpointRequests.Clear();
                }

                foreach (var (pendingCommand, pendingArgs) in pending)
                {
                    baseBackend.ApplyBufferedRequest(pendingCommand, pendingArgs);
                }
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            backend.Dispose();
            SendErrorResponse(requestSeq, command, ex.Message);
            return;
        }

        _backend = backend;
        SendSuccessResponse(requestSeq, command, new JsonObject());
    }

    private bool CheckAuthToken(int requestSeq, string command, JsonObject? args)
    {
        if (_expectedAuthToken is null)
        {
            return true;
        }

        var provided = args?["authToken"]?.GetValue<string>() ?? string.Empty;
        var expectedBytes = Encoding.UTF8.GetBytes(_expectedAuthToken);
        var providedBytes = Encoding.UTF8.GetBytes(provided);
        if (expectedBytes.Length != providedBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
        {
            SendErrorResponse(requestSeq, command, "authToken 无效：远程调试需要正确的访问令牌。");
            return false;
        }

        return true;
    }

    private static PathMapper ParsePathMappings(JsonObject? args)
    {
        if (args?["pathMappings"] is not JsonArray mappings)
        {
            return PathMapper.Empty;
        }

        var pairs = new List<(string ClientRoot, string ServerRoot)>();
        foreach (var entry in mappings)
        {
            var clientRoot = entry?["localRoot"]?.GetValue<string>();
            var serverRoot = entry?["remoteRoot"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(clientRoot) && !string.IsNullOrWhiteSpace(serverRoot))
            {
                pairs.Add((clientRoot, serverRoot));
            }
        }

        return pairs.Count == 0 ? PathMapper.Empty : new PathMapper(pairs);
    }

    private void StopBackend()
    {
        var backend = Interlocked.Exchange(ref _backend, null);
        backend?.Stop();
        backend?.Dispose();
    }

    private static JsonObject CreatePendingBreakpointResponse(string command, JsonObject? args)
    {
        var breakpoints = new JsonArray();
        if (command == "setBreakpoints")
        {
            var id = 1;
            if (args?["breakpoints"] is JsonArray bpArray)
            {
                foreach (var item in bpArray)
                {
                    if (item is JsonObject obj && obj["line"] != null)
                    {
                        breakpoints.Add(new JsonObject
                        {
                            ["id"] = id++,
                            ["verified"] = true,
                            ["line"] = obj["line"]!.GetValue<int>()
                        });
                    }
                }
            }
            else if (args?["lines"] is JsonArray lines)
            {
                foreach (var item in lines)
                {
                    if (item != null)
                    {
                        breakpoints.Add(new JsonObject
                        {
                            ["id"] = id++,
                            ["verified"] = true,
                            ["line"] = item.GetValue<int>()
                        });
                    }
                }
            }
        }
        else if (command == "setFunctionBreakpoints")
        {
            var id = 1;
            if (args?["breakpoints"] is JsonArray funcArray)
            {
                foreach (var item in funcArray)
                {
                    if (item is JsonObject obj && !string.IsNullOrWhiteSpace(obj["name"]?.GetValue<string>()))
                    {
                        breakpoints.Add(new JsonObject { ["id"] = id++, ["verified"] = true });
                    }
                }
            }
        }
        else
        {
            breakpoints.Add(new JsonObject { ["verified"] = true, ["id"] = "caught" });
            breakpoints.Add(new JsonObject { ["verified"] = true, ["id"] = "uncaught" });
        }

        return new JsonObject { ["breakpoints"] = breakpoints };
    }

    private void WriteMessage(JsonObject payload)
    {
        var jsonBytes = Encoding.UTF8.GetBytes(payload.ToJsonString());
        var headerBytes = Encoding.ASCII.GetBytes($"Content-Length: {jsonBytes.Length}\r\n\r\n");

        lock (_writeLock)
        {
            if (_disposed) return;
            _output.Write(headerBytes, 0, headerBytes.Length);
            _output.Write(jsonBytes, 0, jsonBytes.Length);
            _output.Flush();
        }
    }

    private async Task<string?> ReadMessageAsync(CancellationToken cancellationToken)
    {
        var contentLength = -1;
        var headerLine = new List<byte>(64);
        var singleByte = new byte[1];

        while (true)
        {
            var read = await _input.ReadAsync(singleByte.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return null;
            }

            var b = singleByte[0];
            if (b == (byte)'\n')
            {
                if (headerLine.Count > 0 && headerLine[^1] == (byte)'\r')
                {
                    headerLine.RemoveAt(headerLine.Count - 1);
                }

                if (headerLine.Count == 0)
                {
                    if (contentLength >= 0)
                    {
                        break;
                    }
                    continue;
                }

                var lineText = Encoding.ASCII.GetString([.. headerLine]);
                headerLine.Clear();

                if (lineText.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    var lenStr = lineText["Content-Length:".Length..].Trim();
                    int.TryParse(lenStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out contentLength);
                }
            }
            else
            {
                headerLine.Add(b);
            }
        }

        if (contentLength < 0)
        {
            return null;
        }

        if (contentLength > 16 * 1024 * 1024)
        {
            return null;
        }

        var bodyBytes = new byte[contentLength];
        var offset = 0;
        while (offset < contentLength)
        {
            var n = await _input.ReadAsync(bodyBytes.AsMemory(offset, contentLength - offset), cancellationToken)
                .ConfigureAwait(false);
            if (n == 0)
            {
                return null;
            }
            offset += n;
        }

        return Encoding.UTF8.GetString(bodyBytes);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _sessionEnded = true;
        var backend = Interlocked.Exchange(ref _backend, null);
        backend?.Dispose();
    }
}
