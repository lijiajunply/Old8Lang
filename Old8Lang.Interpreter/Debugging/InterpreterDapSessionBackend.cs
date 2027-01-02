using System.Text.Json.Nodes;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Statement;
using Old8Lang.Debugging;
using Old8Lang.Execution;
using Old8Lang.LangParser;
using Old8Lang.Profiler;
using Old8Lang.Testing;
using Old8Lang.TypeSystem;

namespace Old8Lang.Interpreter.Dap;

/// <summary>
/// 基于 <see cref="LangInterpreter"/> 执行状态的 DAP 解释模式会话后端。
/// </summary>
public sealed class InterpreterDapSessionBackend : DapSessionBackendBase
{
    private VariateManager? _interpreterManager;
    private BlockStatement? _interpreterRoot;
    private InterpreterExecutionHook? _interpreterHook;
    private VariateManager? _pausedInterpreterManager;
    private readonly List<VariateManager> _pausedInterpreterManagers = [];
    private readonly Dictionary<string, InterpreterFunctionMetrics> _interpreterMetrics = new(StringComparer.Ordinal);
    private TestRunRecorder? _testRunRecorder;
    private Thread? _interpreterThread;

    private sealed class InterpreterFunctionMetrics
    {
        public long AllocatedBytes;
    }

    /// <inheritdoc />
    protected override bool SupportsCaughtExceptions => false;

    /// <inheritdoc />
    public override void Launch(DapLaunchOptions options, IDapProtocolSink protocol)
    {
        ArgumentNullException.ThrowIfNull(options);
        StoreLaunchOptions(options);
        base.Launch(options, protocol);
        var sourceText = File.ReadAllText(options.ProgramPath);
        _testRunRecorder?.Dispose();
        _testRunRecorder = CreateTestRunRecorder(options.RawArguments, options.ProgramPath, sourceText);
        StartInterpreterSession(options.ProgramPath, sourceText, options.StandardLibraries);
    }

    private void StartInterpreterSession(string fullProgramPath, string sourceText,
        ModuleSystem.StandardLibrary.StandardLibraryCatalog standardLibraries)
    {
        var manager = new VariateManager
        {
            StandardLibraries = standardLibraries,
            Path = fullProgramPath
        };
        manager.LangInfo ??= Apis.ReadJson();
        var interpreterHost = new DebugInterpreterHost(manager);
        manager.Interpreter = interpreterHost;
        TypeChecker.Initialize(manager);
        manager.Set(new LangId("Task"), TaskClassLangValue.GetInstance());
        manager.Set(new LangId("Thread"), ThreadClassLangValue.GetInstance());
        manager.Set(new LangId("TaskScheduler"), TaskSchedulerClassLangValue.GetInstance());
        manager.Set(new LangId("Bytes"), BytesConstructor.GetInstance());
        manager.Set(new LangId("CancellationTokenSource"), CancellationTokenSourceConstructor.GetInstance());
        manager.Set(new LangId("TaskCompletionSource"), TaskCompletionSourceConstructor.GetInstance());
        manager.Set(new LangId("Assert"), AssertClassLangValue.GetInstance());
        manager.Set(new LangId("TestRunner"), TestRunnerClassLangValue.GetInstance());
        manager.Set(new LangId("Mock"), MockLibClassLangValue.GetInstance());

        var root = BuildInterpreterAst(sourceText, fullProgramPath);

        lock (StateLock)
        {
            _interpreterManager = manager;
            _interpreterRoot = root;
            _interpreterHook = NoDebug ? null : new InterpreterExecutionHook(this, StopOnEntry);
            // 同时挂到管理器与解释器上：模块/闭包克隆出来的管理器可能早于钩子创建，
            // 解释器级钩子保证这些作用域仍然能被调试。
            manager.DebugHook = _interpreterHook;
            interpreterHost.DebugHook = _interpreterHook;
        }
    }

    private static BlockStatement BuildInterpreterAst(string sourceText, string? fileName)
    {
        var (tokens, headerDirectives) = LangTokenizer.TokenizeWithDirectives(sourceText, null);
        var parser = new LangParser.LangParser(tokens, headerDirectives, sourceText, fileName);
        return parser.ParseProgram();
    }

    /// <summary>
    /// 供解释模式复用的最小 <see cref="ILangInterpreter"/> 实现：只补齐泛型推断与模块缓存需要的能力。
    /// </summary>
    private sealed class DebugInterpreterHost(VariateManager manager) : ILangInterpreter
    {
        public VariateManager Manager { get; } = manager;

        public TypeAnnotationManager TypeAnnotationManager { get; } = new(manager);

        public IPerformanceMonitor? PerformanceMonitor => null;

        public IDebugExecutionHook? DebugHook { get; set; }

        public Dictionary<string, BlockStatement> ModuleCache { get; } = new();

        public AbsOutputProvider OutputProvider { get; } = new ConsoleOutputProvider();

        public BlockStatement Build(string code, string? fileName = null) => BuildInterpreterAst(code, fileName);

        public BlockStatement Build(string code, string? fileName, PreprocessorSymbols? preprocessorSymbols)
            => BuildInterpreterAst(code, fileName);
    }

    /// <inheritdoc />
    protected override void StartExecution()
    {
        _interpreterThread = new Thread(RunInterpreterLoop)
        {
            IsBackground = true,
            Name = "Old8Lang-DAP-Interpreter"
        };
        _interpreterThread.Start();
    }

    private void RunInterpreterLoop()
    {
        var manager = _interpreterManager;
        var root = _interpreterRoot;
        if (manager is null || root is null)
        {
            return;
        }

        try
        {
            ExecutionModeDispatcher.Execute(root, manager);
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
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            if (AbortRequested)
            {
                _testRunRecorder?.Abort();
                _testRunRecorder = null;
                Protocol.SendEvent("exited", new JsonObject { ["exitCode"] = 0 });
                Protocol.SendEvent("terminated", new JsonObject());
                return;
            }

            _testRunRecorder?.MarkFailure(ex.Message);
            _testRunRecorder?.Dispose();
            _testRunRecorder = null;
            try
            {
                if (StopOnUncaughtExceptions && !NoDebug && _interpreterHook is { } hook)
                {
                    lock (StateLock)
                    {
                        PausedExceptionDescription = ex.Message;
                        PausedExceptionType = ex.GetType().Name;
                    }

                    var position = hook.LastPosition ?? new SourcePosition(1, 1);
                    PauseInterpreter(position, hook.CurrentFunctionName, manager, "exception");
                }
            }
            catch (DapAbortException)
            {
                _testRunRecorder?.Abort();
                _testRunRecorder = null;
                Protocol.SendEvent("exited", new JsonObject { ["exitCode"] = 0 });
                Protocol.SendEvent("terminated", new JsonObject());
                return;
            }

            Protocol.SendOutputEvent("stderr", $"运行时错误: {ex.Message}\n");
            Protocol.SendEvent("exited", new JsonObject { ["exitCode"] = 1 });
            Protocol.SendEvent("terminated", new JsonObject());
        }
        finally
        {
            _testRunRecorder?.Dispose();
            _testRunRecorder = null;
            lock (StateLock)
            {
                PausedSnapshot = null;
                _pausedInterpreterManager = null;
                _pausedInterpreterManagers.Clear();
            }
        }
    }

    internal void RecordInterpreterFunctionExecution(string functionName, double elapsedMilliseconds, long allocatedBytes)
    {
        _ = elapsedMilliseconds;
        lock (StateLock)
        {
            if (!_interpreterMetrics.TryGetValue(functionName, out var metrics))
            {
                metrics = new InterpreterFunctionMetrics();
                _interpreterMetrics[functionName] = metrics;
            }

            metrics.AllocatedBytes += Math.Max(0, allocatedBytes);
        }
    }

    private List<KeyValuePair<string, InterpreterFunctionMetrics>> EnabledInterpreterFunctionMetrics()
    {
        lock (StateLock)
        {
            return [.. _interpreterMetrics
                .Where(pair => pair.Value.AllocatedBytes > 0)
                .OrderByDescending(pair => pair.Value.AllocatedBytes)];
        }
    }

    internal void PauseInterpreter(SourcePosition position, string functionName, VariateManager manager, string reason,
        string? sourcePath = null)
    {
        if (AbortRequested)
        {
            throw new DapAbortException();
        }

        var hook = _interpreterHook;
        var frames = new List<DapPausedFrameSnapshot>();
        var callFrames = hook?.SnapshotFrames() ?? [];
        if (callFrames.Count == 0)
        {
            callFrames = [new InterpreterFrame(functionName, position, manager)];
        }

        // hook 中按“外层 -> 内层”的顺序压栈，而 DAP 要求第 0 帧是最内层：
        // 反转后再分配行号，保证第 0 帧使用当前暂停位置，其余帧使用各自的调用点。
        var ordered = new List<InterpreterFrame>(callFrames.Count);
        for (var i = callFrames.Count - 1; i >= 0; i--)
        {
            ordered.Add(callFrames[i]);
        }

        var pausedManagers = new List<VariateManager>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var frame = ordered[i];
            // 入栈时记录的是“调用者”的管理器：第 0 帧（最内层）用当前执行管理器，
            // 其余帧用更深一帧记录的调用者管理器，正好对应该帧函数体的作用域。
            var frameManager = i == 0
                ? manager
                : ordered[i - 1].Manager ?? manager;
            pausedManagers.Add(frameManager);

            var locals = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (name, value) in frameManager.GetVisibleVariables())
            {
                locals[name] = value;
            }

            var isTop = i == 0;
            frames.Add(new DapPausedFrameSnapshot
            {
                FrameId = i + 1,
                FunctionName = frame.Name,
                SourcePath = NormalizePath(isTop
                    ? sourcePath ?? (frame.Position.FileName is { Length: > 0 } topFile
                        ? topFile
                        : ProgramPath ?? string.Empty)
                    : frame.Position.FileName is { Length: > 0 } file
                        ? file
                        : ProgramPath ?? string.Empty),
                InstructionPointerReference = $"{frame.Name}@{Math.Max(1, isTop ? position.Line : frame.Position.Line)}",
                Line = Math.Max(1, isTop ? position.Line : frame.Position.Line),
                Column = Math.Max(1, isTop ? position.Column : frame.Position.Column),
                Locals = locals
            });
        }

        var globals = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in manager.GetGlobalVariablesSnapshot())
        {
            globals[name] = value;
        }

        var snapshot = new DapPausedSnapshot
        {
            Frames = frames,
            Globals = globals
        };

        lock (StateLock)
        {
            if (AbortRequested)
            {
                throw new DapAbortException();
            }

            PausedSnapshot = snapshot;
            PausedTopLine = Math.Max(1, position.Line);
            _pausedInterpreterManager = manager;
            _pausedInterpreterManagers.Clear();
            _pausedInterpreterManagers.AddRange(pausedManagers);
            ResumeGate.Reset();
        }

        SendStoppedEvent(reason);
        ResumeGate.Wait();

        lock (StateLock)
        {
            PausedSnapshot = null;
            _pausedInterpreterManager = null;
            _pausedInterpreterManagers.Clear();
        }

        if (AbortRequested)
        {
            throw new DapAbortException();
        }
    }

    private VariateManager? GetInterpreterManagerForFrame(int? frameId)
    {
        lock (StateLock)
        {
            if (_pausedInterpreterManagers.Count == 0)
            {
                return _pausedInterpreterManager;
            }

            var index = (frameId ?? 1) - 1;
            if (index < 0 || index >= _pausedInterpreterManagers.Count)
            {
                index = 0;
            }

            return _pausedInterpreterManagers[index];
        }
    }

    /// <inheritdoc />
    protected override IDebugVariableProvider CreateEvaluationProvider(DapPausedFrameSnapshot? frame, int? frameId)
    {
        return GetInterpreterManagerForFrame(frameId) is { } manager
            ? new LangValueDebugVariableProvider(manager)
            : base.CreateEvaluationProvider(frame, frameId);
    }

    /// <inheritdoc />
    protected override void PopulateRuntimeSpecificVariables(DapPausedSnapshot snapshot,
        Action<string, object?> add)
    {
        _ = snapshot;
        if (_interpreterHook is null)
        {
            return;
        }

        foreach (var (name, metrics) in EnabledInterpreterFunctionMetrics().Take(5))
        {
            add($"alloc:{name}", metrics.AllocatedBytes);
        }
    }

    /// <inheritdoc />
    protected override void OnContinue() => _interpreterHook?.RequestStep(InterpreterStepKind.None);

    /// <inheritdoc />
    protected override void OnNext(int? originLine)
    {
        _ = originLine;
        _interpreterHook?.RequestStep(InterpreterStepKind.Over);
    }

    /// <inheritdoc />
    protected override void OnStepIn(int? originLine)
    {
        _ = originLine;
        _interpreterHook?.RequestStep(InterpreterStepKind.Into);
    }

    /// <inheritdoc />
    protected override void OnStepOut() => _interpreterHook?.RequestStep(InterpreterStepKind.Out);

    /// <inheritdoc />
    protected override void OnPause() => _interpreterHook?.RequestPause();

    /// <inheritdoc />
    protected override void StopCore()
    {
        var thread = _interpreterThread;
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

    internal bool AbortRequestedFlag => AbortRequested;
    internal bool NoDebugFlag => NoDebug;
    internal IDapProtocolSink ProtocolSink => Protocol;
    internal bool TryGetBreakpointFromHook(string filePath, int line, out DapBreakpointSpec breakpoint) =>
        TryGetLineBreakpoint(filePath, line, out breakpoint);
    internal List<DapFunctionBreakpointSpec> SnapshotFunctionBreakpointsFromHook() => SnapshotFunctionBreakpoints();

}
