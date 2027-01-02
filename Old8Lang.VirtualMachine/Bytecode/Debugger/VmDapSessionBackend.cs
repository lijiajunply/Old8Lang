using System.Text.Json.Nodes;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.VM;
using Old8Lang.Debugging;
using Old8Lang.LangParser;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Testing;

namespace Old8Lang.Bytecode.Debugger;

/// <summary>
/// 基于 <see cref="VirtualMachine"/> 与 <see cref="VMDebugger"/> 的 DAP 会话后端。
/// </summary>
public sealed partial class VmDapSessionBackend(StandardLibraryCatalog standardLibraries) : DapSessionBackendBase
{
    private readonly StandardLibraryCatalog _standardLibraries = standardLibraries;
    private BytecodeFile? _bytecodeFile;
    private VirtualMachine? _vm;
    private VMDebugger? _debugger;
    private TestRunRecorder? _testRunRecorder;
    private Thread? _vmThread;

    /// <inheritdoc />
    public override void Launch(DapLaunchOptions options, IDapProtocolSink protocol)
    {
        ArgumentNullException.ThrowIfNull(options);
        StoreLaunchOptions(options);
        base.Launch(options, protocol);

        // 解析并编译为字节码
        var sourceText = File.ReadAllText(options.ProgramPath);
        _testRunRecorder?.Dispose();
        _testRunRecorder = CreateTestRunRecorder(options.RawArguments, options.ProgramPath, sourceText);

        var tokens = LangTokenizer.Tokenize(sourceText);
        var parser = new LangParser.LangParser(tokens, sourceText, options.ProgramPath);
        var ast = parser.ParseProgram();

        var compiler = new BytecodeCompiler(_standardLibraries)
        {
            EnableTypeChecking = false,
            EnableTypeInference = true
        };
        var bytecodeFile = compiler.Compile(ast, options.ProgramPath);
        _bytecodeFile = bytecodeFile;

        var vm = VirtualMachine.Create(
            bytecodeFile, options.NoDebug ? VmJitPolicy.Default : VmJitPolicy.Off, options.WorkingDirectory,
            _standardLibraries);
        var debugger = new VMDebugger(bytecodeFile.DebugInfo);
        debugger.Start();

        if (!options.NoDebug)
        {
            vm.Debugger = debugger;
            vm.DebugPaused = OnVmPaused;
            vm.ModuleLoaded += OnModuleLoaded;
            debugger.ConditionEvaluator = EvaluateConditionOnCurrentFrame;
            debugger.StopOnCaughtExceptions = StopOnCaughtExceptions;
            debugger.StopOnUncaughtExceptions = StopOnUncaughtExceptions;
            debugger.LogMessageSink = message => Protocol.SendOutputEvent("console", message + "\n");
            debugger.LogMessageFormatter = FormatLogMessage;
        }

        lock (StateLock)
        {
            _vm = vm;
            _debugger = debugger;
        }

        // 将 launch 之前已经下发的断点安装到 VM 中
        ReapplyAllBreakpoints();
    }

    /// <inheritdoc />
    protected override void StartExecution()
    {
        VirtualMachine? vm;
        VMDebugger? debugger;
        lock (StateLock)
        {
            vm = _vm;
            debugger = _debugger;
        }

        if (vm is null)
        {
            return;
        }

        if (StopOnEntry && !NoDebug && debugger is not null)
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
            Protocol.SendEvent("exited", new JsonObject { ["exitCode"] = 0 });
            Protocol.SendEvent("terminated", new JsonObject());
        }
        catch (DapAbortException)
        {
            _testRunRecorder?.Abort();
            _testRunRecorder = null;
            Protocol.SendEvent("exited", new JsonObject { ["exitCode"] = 0 });
            Protocol.SendEvent("terminated", new JsonObject());
        }
        // DAP 线程/请求隔离边界：语言运行时或处理器可抛任意非致命异常，必须转成协议错误事件而不是终止进程。
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            _testRunRecorder?.MarkFailure(ex.Message);
            _testRunRecorder?.Dispose();
            _testRunRecorder = null;
            Protocol.SendOutputEvent("stderr", $"运行时错误: {ex.Message}\n");
            Protocol.SendEvent("exited", new JsonObject { ["exitCode"] = 1 });
            Protocol.SendEvent("terminated", new JsonObject());
        }
        finally
        {
            _testRunRecorder?.Dispose();
            _testRunRecorder = null;
            ClearPausedState();
        }
    }

    private void OnVmPaused(VirtualMachine vm, CallFrame currentFrame, Instruction instruction)
    {
        if (AbortRequested)
        {
            throw new DapAbortException();
        }

        var snapshot = CaptureSnapshot(vm, currentFrame, instruction);
        var reason = _debugger?.LastStopReason ?? "step";
        if (reason == "exception")
        {
            PausedExceptionDescription = _debugger?.LastExceptionDescription;
            PausedExceptionType = _debugger?.LastExceptionValue?.GetType().Name;
        }

        PublishPaused(snapshot, instruction.LineNumber ?? 0, reason);
    }

    private DapPausedSnapshot CaptureSnapshot(VirtualMachine vm, CallFrame topFrame, Instruction topInstruction)
    {
        var liveFrames = vm.GetLiveCallStackFrames();
        var frames = new List<DapPausedFrameSnapshot>();

        if (liveFrames.Count == 0)
        {
            frames.Add(CreateFrameSnapshot(0, topFrame, topInstruction.LineNumber, topInstruction.ColumnNumber,
                topInstruction.SourceFile));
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

        return new DapPausedSnapshot
        {
            Frames = frames,
            Globals = globals
        };
    }

    private DapPausedFrameSnapshot CreateFrameSnapshot(int frameId, CallFrame frame, int? line, int? column,
        string? sourceFile)
    {
        var locals = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (k, v) in VirtualMachine.GetFrameVariables(frame))
        {
            locals[k] = v;
        }

        var resolvedPath = !string.IsNullOrWhiteSpace(sourceFile) && File.Exists(sourceFile)
            ? Path.GetFullPath(sourceFile)
            : ProgramPath ?? sourceFile ?? string.Empty;

        var instructionOffset = Math.Max(0, frame.IP - 1);

        return new DapPausedFrameSnapshot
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

    /// <inheritdoc />
    protected override void OnContinue() => _debugger?.Continue();

    /// <inheritdoc />
    protected override void OnNext(int? originLine) => _debugger?.StepOver(originLine);

    /// <inheritdoc />
    protected override void OnStepIn(int? originLine) => _debugger?.StepInto(originLine);

    /// <inheritdoc />
    protected override void OnStepOut() => _debugger?.StepOut();

    /// <inheritdoc />
    protected override void OnPause() => _debugger?.Pause();

    /// <inheritdoc />
    protected override void StopCore()
    {
        var thread = _vmThread;
        if (thread is { IsAlive: true })
        {
            thread.Join(TimeSpan.FromSeconds(2));
        }
    }

    /// <inheritdoc />
    protected override void DisposeCore()
    {
        _testRunRecorder?.Dispose();
        _testRunRecorder = null;
    }
}
