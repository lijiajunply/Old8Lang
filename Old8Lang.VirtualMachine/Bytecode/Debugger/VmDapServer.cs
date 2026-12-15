using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.Profiler;
using Old8Lang.Bytecode.VM;
using Old8Lang.Debugging;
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
            catch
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
        catch (Exception ex)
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

        var vm = new VirtualMachine(bytecodeFile, _workingDirectory, _standardLibraries);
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
                pairs.Add((clientRoot!, serverRoot!));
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

    private void HandleSetFunctionBreakpoints(int requestSeq, JsonObject? args)
    {
        var requested = new List<PendingFunctionBreakpoint>();
        if (args?["breakpoints"] is JsonArray bpArray)
        {
            foreach (var item in bpArray)
            {
                if (item is JsonObject obj)
                {
                    var name = obj["name"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        var condition = obj["condition"]?.GetValue<string>();
                        requested.Add(new PendingFunctionBreakpoint(name.Trim(), condition));
                    }
                }
            }
        }

        lock (_stateLock)
        {
            _functionBreakpoints.Clear();
            _functionBreakpoints.AddRange(requested);
        }

        var responseBps = new JsonArray();
        VirtualMachine? vm;
        VMDebugger? debugger;
        lock (_stateLock)
        {
            vm = _vm;
            debugger = _debugger;
        }

        if (vm != null && debugger != null && !_noDebug)
        {
            debugger.ClearFunctionBreakpoints();
            var id = 1;
            foreach (var bp in requested)
            {
                var verified = vm.AddFunctionEntryBreakpoint(bp.Name, bp.Condition);
                responseBps.Add(new JsonObject
                {
                    ["id"] = id++,
                    ["verified"] = verified
                });
            }
        }
        else
        {
            var id = 1;
            foreach (var _ in requested)
            {
                responseBps.Add(new JsonObject
                {
                    ["id"] = id++,
                    ["verified"] = true
                });
            }
        }

        SendSuccessResponse(requestSeq, "setFunctionBreakpoints", new JsonObject
        {
            ["breakpoints"] = responseBps
        });
    }

    private void HandleConfigurationDone(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "configurationDone", new JsonObject());

        VirtualMachine? vm;
        VMDebugger? debugger;
        lock (_stateLock)
        {
            vm = _vm;
            debugger = _debugger;
        }

        if (_executionMode == "interpreter")
        {
            _vmThread = new Thread(RunInterpreterLoop)
            {
                IsBackground = true,
                Name = "Old8Lang-DAP-Interpreter"
            };
            _vmThread.Start();
            return;
        }

        if (vm == null)
        {
            return;
        }

        if (_stopOnEntry && !_noDebug && debugger != null)
        {
            debugger.PauseOnEntry();
        }

        _vmThread = new Thread(() => RunVmLoop(vm))
        {
            IsBackground = true,
            Name = "Old8Lang-DAP-VM"
        };
        _vmThread.Start();
    }

    private void RunVmLoop(VirtualMachine vm)
    {
        try
        {
            vm.Execute();
            _testRunRecorder?.Dispose();
            _testRunRecorder = null;
            SendEvent("exited", new JsonObject { ["exitCode"] = 0 });
            SendEvent("terminated", new JsonObject());
        }
        catch (DapAbortException)
        {
            _testRunRecorder?.Abort();
            _testRunRecorder = null;
            SendEvent("exited", new JsonObject { ["exitCode"] = 0 });
            SendEvent("terminated", new JsonObject());
        }
        catch (Exception ex)
        {
            _testRunRecorder?.MarkFailure(ex.Message);
            _testRunRecorder?.Dispose();
            _testRunRecorder = null;
            SendOutputEvent("stderr", $"运行时错误: {ex.Message}\n");
            SendEvent("exited", new JsonObject { ["exitCode"] = 1 });
            SendEvent("terminated", new JsonObject());
        }
        finally
        {
            _testRunRecorder?.Dispose();
            _testRunRecorder = null;
            lock (_stateLock)
            {
                _pausedSnapshot = null;
            }
        }
    }

    private void OnVmPaused(VirtualMachine vm, CallFrame currentFrame, Instruction instruction)
    {
        if (_abortRequested)
        {
            throw new DapAbortException();
        }

        var snapshot = CaptureSnapshot(vm, currentFrame, instruction);
        var reason = _debugger?.LastStopReason ?? "step";
        if (reason == "exception")
        {
            _pausedExceptionDescription = _debugger?.LastExceptionDescription;
            _pausedExceptionType = _debugger?.LastExceptionValue?.GetType().Name;
        }

        lock (_stateLock)
        {
            _pausedSnapshot = snapshot;
            _pausedTopLine = instruction.LineNumber ?? 0;
            _resumeGate.Reset();
        }

        SendEvent("stopped", new JsonObject
        {
            ["reason"] = reason,
            ["threadId"] = MainThreadId,
            ["allThreadsStopped"] = true
        });

        // 阻塞 VM 线程，等待客户端下发 continue / next / stepIn / stepOut / disconnect
        _resumeGate.Wait();

        if (_abortRequested)
        {
            throw new DapAbortException();
        }
    }

    private PausedSnapshot CaptureSnapshot(VirtualMachine vm, CallFrame topFrame, Instruction topInstruction)
    {
        var liveFrames = vm.GetLiveCallStackFrames();
        var frames = new List<PausedFrameSnapshot>();

        if (liveFrames.Count == 0)
        {
            frames.Add(CreateFrameSnapshot(0, topFrame, topInstruction.LineNumber, topInstruction.ColumnNumber, topInstruction.SourceFile));
        }
        else
        {
            for (var i = 0; i < liveFrames.Count; i++)
            {
                var frame = liveFrames[i];
                int? line;
                int? col;
                string? file;

                if (i == 0)
                {
                    line = topInstruction.LineNumber;
                    col = topInstruction.ColumnNumber;
                    file = topInstruction.SourceFile;
                }
                else
                {
                    var instIndex = Math.Clamp(frame.IP - 1, 0, Math.Max(0, frame.Function.Instructions.Count - 1));
                    var inst = frame.Function.Instructions.Count > 0 ? frame.Function.Instructions[instIndex] : null;
                    line = inst?.LineNumber;
                    col = inst?.ColumnNumber;
                    file = inst?.SourceFile;
                }

                frames.Add(CreateFrameSnapshot(i + 1, frame, line, col, file));
            }
        }

        var globals = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (k, v) in vm.GetGlobalVariables())
        {
            globals[k] = v;
        }

        return new PausedSnapshot
        {
            Frames = frames,
            Globals = globals
        };
    }

    private PausedFrameSnapshot CreateFrameSnapshot(
        int frameId,
        CallFrame frame,
        int? line,
        int? column,
        string? sourceFile)
    {
        var locals = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (k, v) in VirtualMachine.GetFrameVariables(frame))
        {
            locals[k] = v;
        }

        var resolvedPath = !string.IsNullOrWhiteSpace(sourceFile) && File.Exists(sourceFile)
            ? Path.GetFullPath(sourceFile)
            : _programPath ?? sourceFile ?? string.Empty;

        var instructionOffset = Math.Max(0, frame.IP - 1);

        return new PausedFrameSnapshot
        {
            FrameId = frameId,
            FunctionName = frame.Function.Name,
            SourcePath = resolvedPath,
            InstructionPointerReference = $"{frame.Function.Name}@{instructionOffset}",
            Line = Math.Max(1, line ?? 1),
            Column = Math.Max(1, (column ?? 0) + 1),
            Locals = locals
        };
    }

    private void HandleThreads(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "threads", new JsonObject
        {
            ["threads"] = new JsonArray
            {
                new JsonObject
                {
                    ["id"] = MainThreadId,
                    ["name"] = "Main Thread"
                }
            }
        });
    }

    private void HandleStackTrace(int requestSeq, JsonObject? args)
    {
        PausedSnapshot? snapshot;
        lock (_stateLock)
        {
            snapshot = _pausedSnapshot;
        }

        var startFrame = args?["startFrame"]?.GetValue<int>() ?? 0;
        var levels = args?["levels"]?.GetValue<int>() ?? 0;

        var framesArray = new JsonArray();
        var totalFrames = snapshot?.Frames.Count ?? 0;

        if (snapshot != null)
        {
            var slice = snapshot.Frames.Skip(Math.Max(0, startFrame));
            if (levels > 0)
            {
                slice = slice.Take(levels);
            }

            foreach (var frame in slice)
            {
                var clientPath = _pathMapper.MapServerToClient(frame.SourcePath);
                var source = new JsonObject
                {
                    ["name"] = Path.GetFileName(clientPath),
                    ["path"] = clientPath
                };

                // 客户端可能拿不到远端文件，提供 sourceReference 供 source 请求拉取
                if (!string.IsNullOrWhiteSpace(clientPath) &&
                    !string.Equals(clientPath, _pathMapper.MapServerToClient(_programPath ?? string.Empty),
                        StringComparison.OrdinalIgnoreCase) &&
                    !File.Exists(clientPath))
                {
                    source["sourceReference"] = GetSourceReference(frame.SourcePath);
                }

                framesArray.Add(new JsonObject
                {
                    ["id"] = frame.FrameId,
                    ["name"] = frame.FunctionName,
                    ["line"] = frame.Line,
                    ["column"] = frame.Column,
                    ["instructionPointerReference"] = frame.InstructionPointerReference,
                    ["source"] = source
                });
            }
        }

        SendSuccessResponse(requestSeq, "stackTrace", new JsonObject
        {
            ["stackFrames"] = framesArray,
            ["totalFrames"] = totalFrames
        });
    }

    private void HandleScopes(int requestSeq, JsonObject? args)
    {
        var frameId = args?["frameId"]?.GetValue<int>() ?? 1;
        var localsRef = frameId * 2 + 1;
        var globalsRef = frameId * 2 + 2;
        var runtimeRef = RuntimeScopeBase + frameId;

        SendSuccessResponse(requestSeq, "scopes", new JsonObject
        {
            ["scopes"] = new JsonArray
            {
                new JsonObject
                {
                    ["name"] = "Locals",
                    ["presentationHint"] = "locals",
                    ["variablesReference"] = localsRef,
                    ["expensive"] = false
                },
                new JsonObject
                {
                    ["name"] = "Globals",
                    ["variablesReference"] = globalsRef,
                    ["expensive"] = false
                },
                new JsonObject
                {
                    ["name"] = "Memory & Runtime",
                    ["variablesReference"] = runtimeRef,
                    ["expensive"] = true
                }
            }
        });
    }

    private void HandleVariables(int requestSeq, JsonObject? args)
    {
        var variablesReference = args?["variablesReference"]?.GetValue<int>() ?? 0;
        var variablesArray = new JsonArray();

        PausedSnapshot? snapshot;
        lock (_stateLock)
        {
            snapshot = _pausedSnapshot;
        }

        if (snapshot != null && variablesReference > 0)
        {
            if (variablesReference >= RuntimeScopeBase)
            {
                PopulateRuntimeVariables(snapshot, variablesArray);
            }
            else if (variablesReference >= 1000 && snapshot.ReferenceValues.TryGetValue(variablesReference, out var composite))
            {
                PopulateCompositeVariables(composite, snapshot, variablesArray);
            }
            else
            {
                var isGlobals = (variablesReference % 2) == 0;
                var frameId = (variablesReference - (isGlobals ? 2 : 1)) / 2;

                if (isGlobals)
                {
                    foreach (var (name, value) in snapshot.Globals.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    {
                        variablesArray.Add(CreateVariableJson(name, value, snapshot));
                    }
                }
                else
                {
                    var frame = snapshot.Frames.FirstOrDefault(f => f.FrameId == frameId)
                        ?? snapshot.Frames.FirstOrDefault();
                    if (frame != null)
                    {
                        foreach (var (name, value) in frame.Locals.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                        {
                            variablesArray.Add(CreateVariableJson(name, value, snapshot));
                        }
                    }
                }
            }
        }

        SendSuccessResponse(requestSeq, "variables", new JsonObject
        {
            ["variables"] = variablesArray
        });
    }

    private void HandleEvaluate(int requestSeq, JsonObject? args)
    {
        var expression = (args?["expression"]?.GetValue<string>() ?? string.Empty).Trim();
        var frameId = args?["frameId"]?.GetValue<int>();

        PausedSnapshot? snapshot;
        lock (_stateLock)
        {
            snapshot = _pausedSnapshot;
        }

        if (snapshot == null)
        {
            SendErrorResponse(requestSeq, "evaluate", "调试器当前未处于暂停状态。");
            return;
        }

        var frame = frameId.HasValue
            ? snapshot.Frames.FirstOrDefault(f => f.FrameId == frameId.Value) ?? snapshot.Frames.FirstOrDefault()
            : snapshot.Frames.FirstOrDefault();

        IDebugVariableProvider provider = GetInterpreterManagerForFrame(frameId) is { } interpreterManager
            ? new LangValueDebugVariableProvider(interpreterManager)
            : new DictionaryDebugVariableProvider(frame?.Locals ?? EmptyVariables, snapshot.Globals);
        if (!DebugExpressionEvaluator.Shared.TryEvaluate(expression, provider, out var value, out var error))
        {
            SendErrorResponse(requestSeq, "evaluate", error ?? $"无法求值表达式: {expression}");
            return;
        }

        var childRef = AllocateReferenceIfComposite(value, snapshot);
        SendSuccessResponse(requestSeq, "evaluate", new JsonObject
        {
            ["result"] = FormatValue(value),
            ["type"] = GetValueTypeName(value),
            ["variablesReference"] = childRef
        });
    }

    private void HandleContinue(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "continue", new JsonObject
        {
            ["allThreadsContinued"] = true
        });

        lock (_stateLock)
        {
            _pausedSnapshot = null;
            if (_executionMode == "interpreter")
            {
                _interpreterHook?.RequestStep(InterpreterStepKind.None);
            }
            else
            {
                _debugger?.Continue();
            }

            _resumeGate.Set();
        }
    }

    private void HandleNext(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "next", new JsonObject());

        lock (_stateLock)
        {
            var originLine = _pausedTopLine > 0 ? _pausedTopLine : (int?)null;
            _pausedSnapshot = null;
            if (_executionMode == "interpreter")
            {
                _interpreterHook?.RequestStep(InterpreterStepKind.Over);
            }
            else
            {
                _debugger?.StepOver(originLine);
            }

            _resumeGate.Set();
        }
    }

    private void HandleStepIn(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "stepIn", new JsonObject());

        lock (_stateLock)
        {
            var originLine = _pausedTopLine > 0 ? _pausedTopLine : (int?)null;
            _pausedSnapshot = null;
            if (_executionMode == "interpreter")
            {
                _interpreterHook?.RequestStep(InterpreterStepKind.Into);
            }
            else
            {
                _debugger?.StepInto(originLine);
            }

            _resumeGate.Set();
        }
    }

    private void HandleStepOut(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "stepOut", new JsonObject());

        lock (_stateLock)
        {
            _pausedSnapshot = null;
            if (_executionMode == "interpreter")
            {
                _interpreterHook?.RequestStep(InterpreterStepKind.Out);
            }
            else
            {
                _debugger?.StepOut();
            }

            _resumeGate.Set();
        }
    }

    private void HandlePause(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "pause", new JsonObject());

        lock (_stateLock)
        {
            if (_executionMode == "interpreter")
            {
                _interpreterHook?.RequestPause();
            }
            else
            {
                _debugger?.Pause();
            }
        }
    }

    private void HandleTerminate(int requestSeq)
    {
        StopVmIfRunning();
        SendSuccessResponse(requestSeq, "terminate", new JsonObject());
    }

    private void HandleDisconnect(int requestSeq)
    {
        _sessionEnded = true;
        StopVmIfRunning();
        SendSuccessResponse(requestSeq, "disconnect", new JsonObject());
    }

    private void StopVmIfRunning()
    {
        _abortRequested = true;
        _resumeGate.Set();
        if (_vmThread is { IsAlive: true })
        {
            _vmThread.Join(TimeSpan.FromSeconds(2));
        }
    }

    private bool EvaluateConditionOnCurrentFrame(string condition)
    {
        VirtualMachine? vm;
        lock (_stateLock)
        {
            vm = _vm;
        }

        if (vm == null)
        {
            return true;
        }

        var frames = vm.GetLiveCallStackFrames();
        var locals = frames.Count > 0
            ? VirtualMachine.GetFrameVariables(frames[0])
            : new Dictionary<string, object?>();
        var globals = vm.GetGlobalVariables();

        if (!TryEvaluateExpression(condition, locals, globals, out var result, out _))
        {
            return false;
        }

        return DebugExpressionEvaluator.IsTruthy(result);
    }

    private int GetSourceReference(string path)
    {
        if (_sourceReferences.TryGetValue(path, out var existing))
        {
            return existing;
        }

        var id = _sourceReferences.Count + 1;
        _sourceReferences[path] = id;
        _sourceReferencePaths[id] = path;
        return id;
    }

    private void HandleSource(int requestSeq, JsonObject? args)
    {
        var sourceReference = args?["source"]?["sourceReference"]?.GetValue<int>() ?? 0;
        string? path = null;
        if (sourceReference > 0 && _sourceReferencePaths.TryGetValue(sourceReference, out var known))
        {
            path = known;
        }
        else
        {
            var requested = args?["source"]?["path"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(requested))
            {
                path = _pathMapper.MapClientToServer(requested);
            }
        }

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            SendErrorResponse(requestSeq, "source", $"找不到源文件: {path ?? "(未提供)"}");
            return;
        }

        try
        {
            SendSuccessResponse(requestSeq, "source", new JsonObject
            {
                ["content"] = File.ReadAllText(path),
                ["mimeType"] = "text/plain"
            });
        }
        catch (Exception ex)
        {
            SendErrorResponse(requestSeq, "source", $"读取源文件失败: {ex.Message}");
        }
    }

    private void HandleDisassemble(int requestSeq, JsonObject? args)
    {
        var bytecodeFile = _bytecodeFile;
        if (bytecodeFile is null)
        {
            SendErrorResponse(requestSeq, "disassemble", "当前没有已加载的字节码。");
            return;
        }

        FunctionMetadata? function = null;
        var baseOffset = 0;
        var memoryReference = args?["memoryReference"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(memoryReference))
        {
            var separator = memoryReference.LastIndexOf('@');
            var functionName = separator > 0 ? memoryReference[..separator] : memoryReference;
            if (separator > 0 && int.TryParse(memoryReference[(separator + 1)..], out var parsedOffset))
            {
                baseOffset = parsedOffset;
            }

            function = bytecodeFile.Functions.FirstOrDefault(f => f.Name == functionName);
        }
        else
        {
            var frames = _vm?.GetLiveCallStackFrames();
            if (frames is { Count: > 0 })
            {
                function = frames[0].Function;
                baseOffset = Math.Max(0, frames[0].IP - 1);
            }
        }

        if (function is null)
        {
            SendErrorResponse(requestSeq, "disassemble", $"找不到函数: {memoryReference}");
            return;
        }

        var offset = args?["offset"]?.GetValue<int>() ?? 0;
        var requestedCount = args?["count"]?.GetValue<int>() ?? 0;
        var start = Math.Clamp(baseOffset + offset, 0, function.Instructions.Count);
        var take = requestedCount > 0
            ? Math.Min(requestedCount, function.Instructions.Count - start)
            : function.Instructions.Count - start;
        take = Math.Min(take, 2000);

        var instructions = new JsonArray();
        for (var i = start; i < start + take; i++)
        {
            var instruction = function.Instructions[i];
            var entry = new JsonObject
            {
                ["address"] = i,
                ["instruction"] = FormatDisassembledInstruction(instruction)
            };

            if (instruction.LineNumber is { } line)
            {
                entry["line"] = line;
                entry["column"] = (instruction.ColumnNumber ?? 0) + 1;
                if (!string.IsNullOrWhiteSpace(instruction.SourceFile))
                {
                    entry["location"] = new JsonObject
                    {
                        ["name"] = Path.GetFileName(instruction.SourceFile),
                        ["path"] = _pathMapper.MapServerToClient(instruction.SourceFile)
                    };
                }
            }

            instructions.Add(entry);
        }

        SendSuccessResponse(requestSeq, "disassemble", new JsonObject
        {
            ["instructions"] = instructions
        });
    }

    private static string FormatDisassembledInstruction(Instruction instruction)
    {
        var operand = instruction.Operand switch
        {
            null => string.Empty,
            string text => $"\"{text}\"",
            int[] offsets => "[" + string.Join(", ", offsets) + "]",
            IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => instruction.Operand.ToString() ?? string.Empty
        };

        return string.IsNullOrEmpty(operand)
            ? instruction.OpCode.ToString()
            : $"{instruction.OpCode} {operand}";
    }

    private void HandleSetExceptionBreakpoints(int requestSeq, JsonObject? args)
    {
        var caught = false;
        var uncaught = false;
        if (args?["filters"] is JsonArray filters)
        {
            foreach (var filter in filters)
            {
                var id = filter?.GetValue<string>();
                if (string.Equals(id, "caught", StringComparison.OrdinalIgnoreCase))
                {
                    caught = true;
                }
                else if (string.Equals(id, "uncaught", StringComparison.OrdinalIgnoreCase))
                {
                    uncaught = true;
                }
            }
        }

        // 解释模式没有字节码级的 throw 钩子，只能可靠捕获“未捕获异常”：
        // 已捕获异常在解释器内部被 try 吞掉，这里明确标记为不支持，
        // 避免客户端显示已验证却不生效。
        var caughtSupported = _executionMode != "interpreter";
        _stopOnCaughtExceptions = caught && caughtSupported;
        _stopOnUncaughtExceptions = uncaught;

        VMDebugger? debugger;
        lock (_stateLock)
        {
            debugger = _debugger;
        }

        if (debugger is not null)
        {
            debugger.StopOnCaughtExceptions = caught && caughtSupported;
            debugger.StopOnUncaughtExceptions = uncaught;
        }

        SendSuccessResponse(requestSeq, "setExceptionBreakpoints", new JsonObject
        {
            ["breakpoints"] = new JsonArray
            {
                new JsonObject { ["verified"] = caught && caughtSupported, ["id"] = "caught" },
                new JsonObject { ["verified"] = uncaught, ["id"] = "uncaught" }
            }
        });
    }

    private void HandleExceptionInfo(int requestSeq)
    {
        var description = _pausedExceptionDescription ?? "未知异常";
        var typeName = _pausedExceptionType ?? "object";
        SendSuccessResponse(requestSeq, "exceptionInfo", new JsonObject
        {
            ["exceptionId"] = typeName,
            ["description"] = description,
            ["breakMode"] = "always",
            ["details"] = new JsonObject
            {
                ["message"] = description,
                ["typeName"] = typeName
            }
        });
    }

    private JsonArray ApplyLineBreakpointsForResponse(string normalizedPath, List<PendingLineBreakpoint> requested)
    {
        var result = new JsonArray();

        if (_executionMode == "interpreter")
        {
            var id = 1;
            foreach (var bp in requested)
            {
                result.Add(new JsonObject
                {
                    ["id"] = id++,
                    ["verified"] = _noDebug || LineExists(normalizedPath, bp.Line),
                    ["line"] = bp.Line
                });
            }

            return result;
        }

        VirtualMachine? vm;
        VMDebugger? debugger;
        lock (_stateLock)
        {
            vm = _vm;
            debugger = _debugger;
        }

        if (vm == null || debugger == null || _noDebug)
        {
            var id = 1;
            foreach (var bp in requested)
            {
                result.Add(new JsonObject
                {
                    ["id"] = id++,
                    ["verified"] = true,
                    ["line"] = bp.Line
                });
            }
            return result;
        }

        // 断点集合已经写入 _lineBreakpoints，整体重挂可以保证跨文件/模块的集合一致。
        ReapplyAllBreakpoints();

        var bpId = 1;
        foreach (var bp in requested)
        {
            var verified = vm.HasBreakpointsAtLine(bp.Line, normalizedPath);
            result.Add(new JsonObject
            {
                ["id"] = bpId++,
                ["verified"] = verified,
                ["line"] = bp.Line
            });
        }

        return result;
    }

    private void ReapplyAllBreakpoints()
    {
        VirtualMachine? vm;
        VMDebugger? debugger;
        List<(string Path, PendingLineBreakpoint Breakpoint)> lineBps;
        List<PendingFunctionBreakpoint> funcBps;

        lock (_stateLock)
        {
            vm = _vm;
            debugger = _debugger;
            lineBps = _lineBreakpoints
                .SelectMany(pair => pair.Value.Select(bp => (pair.Key, bp)))
                .ToList();
            funcBps = [.. _functionBreakpoints];
        }

        if (vm == null || debugger == null || _noDebug)
        {
            return;
        }

        // 每次全量重挂：模块加载后新增的函数需要补挂，按文件分别限定路径可避免同号行误命中。
        debugger.ClearBreakpoints();

        foreach (var (path, bp) in lineBps)
        {
            vm.AddBreakpointsAtLine(bp.Line, bp.Condition, bp.HitCondition, bp.LogMessage, path);
        }

        foreach (var fbp in funcBps)
        {
            vm.AddFunctionEntryBreakpoint(fbp.Name, fbp.Condition);
        }
    }

    private void OnModuleLoaded(string moduleName)
    {
        if (_noDebug)
        {
            return;
        }

        ReapplyAllBreakpoints();
        SendBreakpointChangedEvents();
    }

    private void SendBreakpointChangedEvents()
    {
        VirtualMachine? vm;
        List<(string Path, PendingLineBreakpoint Breakpoint)> lineBps;
        lock (_stateLock)
        {
            vm = _vm;
            lineBps = _lineBreakpoints
                .SelectMany(pair => pair.Value.Select(bp => (pair.Key, bp)))
                .ToList();
        }

        if (vm is null)
        {
            return;
        }

        foreach (var (path, bp) in lineBps)
        {
            SendEvent("breakpoint", new JsonObject
            {
                ["reason"] = "changed",
                ["breakpoint"] = new JsonObject
                {
                    ["verified"] = vm.HasBreakpointsAtLine(bp.Line, path),
                    ["line"] = bp.Line,
                    ["source"] = new JsonObject
                    {
                        ["name"] = Path.GetFileName(path),
                        ["path"] = path
                    }
                }
            });
        }
    }

    /// <summary>把 logMessage 里的 {表达式} 替换成当前帧的值，求值失败的占位符原样保留。</summary>
    private string FormatLogMessage(string template)
    {
        VirtualMachine? vm = _vm;
        if (vm is null)
        {
            return template;
        }

        var frames = vm.GetLiveCallStackFrames();
        IReadOnlyDictionary<string, object?> locals = frames.Count > 0
            ? VirtualMachine.GetFrameVariables(frames[0])
            : EmptyVariables;
        var globals = vm.GetGlobalVariables();

        return Regex.Replace(template, "\\{([^{}]+)\\}", match =>
        {
            var expression = match.Groups[1].Value;
            return TryEvaluateExpression(expression, locals, globals, out var value, out _)
                ? FormatValue(value)
                : match.Value;
        });
    }

    private static JsonObject CreateVariableJson(string name, object? value, PausedSnapshot snapshot)
    {
        var childRef = AllocateReferenceIfComposite(value, snapshot);
        return new JsonObject
        {
            ["name"] = name,
            ["value"] = FormatValue(value),
            ["type"] = GetValueTypeName(value),
            ["variablesReference"] = childRef
        };
    }

    private static int AllocateReferenceIfComposite(object? value, PausedSnapshot snapshot)
    {
        if (value is BytecodeObjectInstance { Fields.Count: > 0 } or IDictionary { Count: > 0 } or IList { Count: > 0 })
        {
            var id = snapshot.NextReferenceId++;
            snapshot.ReferenceValues[id] = value;
            return id;
        }

        return 0;
    }

    /// <summary>
    /// 填充 Memory &amp; Runtime 作用域：暴露调试会话期间的托管堆、累计分配与 GC 统计。
    /// </summary>
    private void PopulateRuntimeVariables(PausedSnapshot snapshot, JsonArray target)
    {
        var gcInfo = GC.GetGCMemoryInfo();
        var process = Process.GetCurrentProcess();

        void Add(string name, object? value) => target.Add(CreateVariableJson(name, value, snapshot));

        Add("Managed heap (bytes)", GC.GetTotalMemory(forceFullCollection: false));
        Add("Total allocated (bytes)", GC.GetTotalAllocatedBytes(precise: false));
        Add("GC heap size (bytes)", gcInfo.HeapSizeBytes);
        Add("Working set (bytes)", process.WorkingSet64);
        Add("Gen 0 collections", GC.CollectionCount(0));
        Add("Gen 1 collections", GC.CollectionCount(1));
        Add("Gen 2 collections", GC.CollectionCount(2));
        Add("GC pause time (%)", Math.Round(gcInfo.PauseTimePercentage, 2));
        Add("Execution mode", _executionMode == "interpreter" ? "interpreter" : "bytecode (VM)");

        if (_interpreterHook is not null)
        {
            foreach (var (name, metrics) in EnabledInterpreterFunctionMetrics().Take(5))
            {
                Add($"alloc:{name}", metrics.AllocatedBytes);
            }
        }

        VirtualMachine? vm;
        lock (_stateLock)
        {
            vm = _vm;
        }

        var profiler = vm?.Profiler;
        if (profiler != null)
        {
            foreach (var profile in profiler.GetFunctionProfiles()
                         .Where(p => p.AllocatedBytes > 0)
                         .OrderByDescending(p => p.AllocatedBytes)
                         .Take(5))
            {
                Add($"alloc:{profile.Name}", profile.AllocatedBytes);
            }
        }
    }

    private static void PopulateCompositeVariables(object? composite, PausedSnapshot snapshot, JsonArray target)
    {
        switch (composite)
        {
            case BytecodeObjectInstance obj:
                foreach (var (field, val) in obj.Fields.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    target.Add(CreateVariableJson(field, val, snapshot));
                }
                break;

            case IDictionary dict:
                foreach (DictionaryEntry entry in dict)
                {
                    var keyName = entry.Key?.ToString() ?? "null";
                    target.Add(CreateVariableJson($"[{keyName}]", entry.Value, snapshot));
                }
                break;

            case IList list:
                for (var i = 0; i < list.Count; i++)
                {
                    target.Add(CreateVariableJson($"[{i}]", list[i], snapshot));
                }
                break;
        }
    }

    /// <summary>
    /// 兼容入口：在帧变量快照上使用统一的只读求值器。
    /// </summary>
    internal static bool TryEvaluateExpression(
        string expression,
        IReadOnlyDictionary<string, object?>? locals,
        IReadOnlyDictionary<string, object?>? globals,
        out object? result,
        [NotNullWhen(false)] out string? error)
    {
        var provider = new DictionaryDebugVariableProvider(locals ?? EmptyVariables, globals);
        return DebugExpressionEvaluator.Shared.TryEvaluate(expression, provider, out result, out error);
    }

    internal static string FormatValue(object? value) => value switch
    {
        null => "null",
        bool b => b ? "true" : "false",
        string s => $"\"{s}\"",
        char c => $"'{c}'",
        long l => l.ToString(CultureInfo.InvariantCulture),
        float f => f.ToString(CultureInfo.InvariantCulture),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        BytecodeObjectInstance obj => $"{obj.ClassName} {{ {string.Join(", ", obj.Fields.Select(kv => $"{kv.Key}: {FormatValue(kv.Value)}"))} }}",
        IDictionary dict => $"{{ {string.Join(", ", dict.Keys.Cast<object?>().Select(k => $"{FormatValue(k)}: {FormatValue(dict[k!])}"))} }}",
        IList list => $"[{string.Join(", ", list.Cast<object?>().Select(FormatValue))}]",
        _ => value.ToString() ?? "null"
    };

    private static string GetValueTypeName(object? value) => value switch
    {
        null => "null",
        int => "int",
        long => "int",
        double or float or decimal => "double",
        bool => "bool",
        string => "string",
        char => "char",
        BytecodeObjectInstance obj => obj.ClassName,
        IDictionary => "dict",
        Array => "array",
        IList => "list",
        _ => value.GetType().Name
    };

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    #region DAP Framing I/O

    private void SendSuccessResponse(int requestSeq, string command, JsonObject body)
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

    private void SendErrorResponse(int requestSeq, string command, string message)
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

    private void SendEvent(string eventName, JsonObject body)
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

                var lineText = Encoding.ASCII.GetString(headerLine.ToArray());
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

    #endregion

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _sessionEnded = true;
        StopVmIfRunning();
        _resumeGate.Dispose();
    }
}
