using System.Text;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using Old8Lang.Bytecode.VM;
using Old8Lang.LangParser;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Testing;

namespace Old8Lang.Bytecode.Debugger;

/// <summary>
/// 基于 <see cref="VirtualMachine"/> 与 <see cref="VMDebugger"/> 的 Debug Adapter Protocol (DAP) 服务端实现。
/// 采用标准 <c>Content-Length</c> 帧协议，支持在 CLI（<c>Old8Lang.App --dap</c>）与进程内流测试中复用。
/// </summary>
public sealed partial class VmDapServer : IDisposable
{
    private const int MainThreadId = 1;
    private const int RuntimeScopeBase = 500_000;

    private static readonly IReadOnlyDictionary<string, object?> EmptyVariables =
        new Dictionary<string, object?>(StringComparer.Ordinal);

    private sealed class DapAbortException : Exception;

    private sealed record PendingLineBreakpoint(
        int Line,
        string? Condition,
        string? HitCondition = null,
        string? LogMessage = null);
    private sealed record PendingFunctionBreakpoint(string Name, string? Condition);

    private sealed class PausedFrameSnapshot
    {
        public required int FrameId { get; init; }
        public required string FunctionName { get; init; }
        public required string SourcePath { get; init; }
        public required int Line { get; init; }
        public required int Column { get; init; }
        public required string InstructionPointerReference { get; init; }
        public required Dictionary<string, object?> Locals { get; init; }
    }

    private sealed class PausedSnapshot
    {
        public required List<PausedFrameSnapshot> Frames { get; init; }
        public required Dictionary<string, object?> Globals { get; init; }
        public Dictionary<int, object?> ReferenceValues { get; } = new();
        public int NextReferenceId = 1000;
    }

    private readonly Stream _input;
    private readonly Stream _output;
    private readonly StandardLibraryCatalog _standardLibraries;
    private readonly Lock _writeLock = new();
    private readonly Lock _stateLock = new();
    private readonly ManualResetEventSlim _resumeGate = new(initialState: false);

    private int _nextSeq = 1;
    private bool _disposed;
    private volatile bool _abortRequested;
    private volatile bool _sessionEnded;

    private string? _programPath;
    private string? _workingDirectory;
    private bool _stopOnEntry;
    private bool _noDebug;
    private bool _stopOnCaughtExceptions;
    private bool _stopOnUncaughtExceptions;
    private string? _pausedExceptionDescription;
    private string? _pausedExceptionType;

    private readonly Dictionary<string, List<PendingLineBreakpoint>> _lineBreakpoints = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PendingFunctionBreakpoint> _functionBreakpoints = [];

    private PathMapper _pathMapper = PathMapper.Empty;
    private BytecodeFile? _bytecodeFile;

    private readonly Dictionary<string, int> _sourceReferences = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, string> _sourceReferencePaths = new();

    private VirtualMachine? _vm;
    private VMDebugger? _debugger;
    private TestRunRecorder? _testRunRecorder;
    private Thread? _vmThread;
    private PausedSnapshot? _pausedSnapshot;
    private int _pausedTopLine;

    private readonly string? _expectedAuthToken;
    private readonly string? _defaultProgramPath;

    public VmDapServer(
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
            catch (Exception caughtException) when (caughtException is System.Text.Json.JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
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

        StopVmIfRunning();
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
                    HandleLaunch(requestSeq, args);
                    break;
                case "attach":
                    HandleAttach(requestSeq, args);
                    break;
                case "disassemble":
                    HandleDisassemble(requestSeq, args);
                    break;
                case "source":
                    HandleSource(requestSeq, args);
                    break;
                case "setBreakpoints":
                    HandleSetBreakpoints(requestSeq, args);
                    break;
                case "setFunctionBreakpoints":
                    HandleSetFunctionBreakpoints(requestSeq, args);
                    break;
                case "setExceptionBreakpoints":
                    HandleSetExceptionBreakpoints(requestSeq, args);
                    break;
                case "exceptionInfo":
                    HandleExceptionInfo(requestSeq);
                    break;
                case "configurationDone":
                    HandleConfigurationDone(requestSeq);
                    break;
                case "threads":
                    HandleThreads(requestSeq);
                    break;
                case "stackTrace":
                    HandleStackTrace(requestSeq, args);
                    break;
                case "scopes":
                    HandleScopes(requestSeq, args);
                    break;
                case "variables":
                    HandleVariables(requestSeq, args);
                    break;
                case "evaluate":
                    HandleEvaluate(requestSeq, args);
                    break;
                case "continue":
                    HandleContinue(requestSeq);
                    break;
                case "next":
                    HandleNext(requestSeq);
                    break;
                case "stepIn":
                    HandleStepIn(requestSeq);
                    break;
                case "stepOut":
                    HandleStepOut(requestSeq);
                    break;
                case "pause":
                    HandlePause(requestSeq);
                    break;
                case "terminate":
                    HandleTerminate(requestSeq);
                    break;
                case "disconnect":
                    HandleDisconnect(requestSeq);
                    break;
                default:
                    SendSuccessResponse(requestSeq, command, new JsonObject());
                    break;
            }
        }
        // DAP 线程/请求隔离边界：语言运行时或处理器可抛任意非致命异常，必须转成协议错误事件而不是终止进程。
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) {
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

    private void HandleLaunch(int requestSeq, JsonObject? args)
    {
        StartDebugSession(requestSeq, "launch", args);
    }

    private void HandleAttach(int requestSeq, JsonObject? args)
    {
        StartDebugSession(requestSeq, "attach", args);
    }

    private void StartDebugSession(int requestSeq, string command, JsonObject? args)
    {
        if (!CheckAuthToken(requestSeq, command, args))
        {
            return;
        }

        ApplyPathMappings(args);

        var program = args?["program"]?.GetValue<string>() ?? _defaultProgramPath;
        if (string.IsNullOrWhiteSpace(program))
        {
            SendErrorResponse(requestSeq, command,
                $"{command} 请求缺少必需的 program 字段（也可在 --dap 命令行用 --program 指定）。");
            return;
        }

        program = _pathMapper.MapClientToServer(program);

        var cwd = args?["cwd"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(cwd))
        {
            cwd = _pathMapper.MapClientToServer(cwd);
        }
        var fullProgramPath = Path.IsPathRooted(program)
            ? Path.GetFullPath(program)
            : Path.GetFullPath(Path.Combine(string.IsNullOrWhiteSpace(cwd) ? Directory.GetCurrentDirectory() : cwd, program));

        if (!File.Exists(fullProgramPath))
        {
            SendErrorResponse(requestSeq, command, $"找不到要调试的 Old8Lang 源文件: {fullProgramPath}");
            return;
        }

        _programPath = fullProgramPath;
        _workingDirectory = !string.IsNullOrWhiteSpace(cwd) && Directory.Exists(cwd)
            ? Path.GetFullPath(cwd)
            : Path.GetDirectoryName(fullProgramPath) ?? Directory.GetCurrentDirectory();
        _stopOnEntry = args?["stopOnEntry"]?.GetValue<bool>() ?? false;
        _noDebug = args?["noDebug"]?.GetValue<bool>() ?? false;

        _executionMode = (args?["mode"]?.GetValue<string>() ?? "vm").Trim().ToLowerInvariant();

        // 解析并编译为字节码
        var sourceText = File.ReadAllText(fullProgramPath);
        ConfigureTestRunRecorder(fullProgramPath, sourceText, args);

        if (_executionMode == "interpreter")
        {
            StartInterpreterSession(fullProgramPath, sourceText);
            SendSuccessResponse(requestSeq, command, new JsonObject());
            return;
        }
        var tokens = LangTokenizer.Tokenize(sourceText);
        var parser = new LangParser.LangParser(tokens, sourceText, fullProgramPath);
        var ast = parser.ParseProgram();

        var compiler = new BytecodeCompiler(_standardLibraries)
        {
            EnableTypeChecking = false,
            EnableTypeInference = true
        };
        var bytecodeFile = compiler.Compile(ast, fullProgramPath);
        _bytecodeFile = bytecodeFile;

        var vm = VirtualMachine.Create(
            bytecodeFile, _noDebug ? VmJitPolicy.Default : VmJitPolicy.Off, _workingDirectory, _standardLibraries);
        var debugger = new VMDebugger(bytecodeFile.DebugInfo);
        debugger.Start();

        if (!_noDebug)
        {
            vm.Debugger = debugger;
            vm.DebugPaused = OnVmPaused;
            vm.ModuleLoaded += OnModuleLoaded;
            debugger.ConditionEvaluator = EvaluateConditionOnCurrentFrame;
            debugger.StopOnCaughtExceptions = _stopOnCaughtExceptions;
            debugger.StopOnUncaughtExceptions = _stopOnUncaughtExceptions;
            debugger.LogMessageSink = message => SendOutputEvent("console", message + "\n");
            debugger.LogMessageFormatter = FormatLogMessage;
        }

        lock (_stateLock)
        {
            _vm = vm;
            _debugger = debugger;
        }

        // 将 launch 之前已经下发的断点安装到 VM 中
        ReapplyAllBreakpoints();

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

    private void ApplyPathMappings(JsonObject? args)
    {
        if (args?["pathMappings"] is not JsonArray mappings)
        {
            return;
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

        _pathMapper = pairs.Count == 0 ? PathMapper.Empty : new PathMapper(pairs);
    }

    private void HandleSetBreakpoints(int requestSeq, JsonObject? args)
    {
        var sourcePath = args?["source"]?["path"]?.GetValue<string>() ?? _programPath ?? string.Empty;
        var normalizedPath = NormalizePath(_pathMapper.MapClientToServer(sourcePath));
        var requested = new List<PendingLineBreakpoint>();

        if (args?["breakpoints"] is JsonArray bpArray)
        {
            foreach (var item in bpArray)
            {
                if (item is JsonObject obj && obj["line"] != null)
                {
                    var line = obj["line"]!.GetValue<int>();
                    var condition = obj["condition"]?.GetValue<string>();
                    var hitCondition = obj["hitCondition"]?.GetValue<string>();
                    var logMessage = obj["logMessage"]?.GetValue<string>();
                    requested.Add(new PendingLineBreakpoint(line, condition, hitCondition, logMessage));
                }
            }
        }
        else if (args?["lines"] is JsonArray linesArray)
        {
            foreach (var item in linesArray)
            {
                if (item != null)
                {
                    requested.Add(new PendingLineBreakpoint(item.GetValue<int>(), null));
                }
            }
        }

        lock (_stateLock)
        {
            _lineBreakpoints[normalizedPath] = requested;
        }

        var verifiedResults = ApplyLineBreakpointsForResponse(normalizedPath, requested);
        SendSuccessResponse(requestSeq, "setBreakpoints", new JsonObject
        {
            ["breakpoints"] = verifiedResults
        });
    }
}

