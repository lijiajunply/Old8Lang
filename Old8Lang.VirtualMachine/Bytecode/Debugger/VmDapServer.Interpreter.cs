using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using DevTools = System.Diagnostics;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Statement;
using Old8Lang.Debugging;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;
using Old8Lang.Profiler;
using Old8Lang.Testing;
using Old8Lang.LangParser;
using System.Text.Json.Nodes;

namespace Old8Lang.Bytecode.Debugger;

public sealed partial class VmDapServer
{
    private string _executionMode = "vm";
    private VariateManager? _interpreterManager;
    private BlockStatement? _interpreterRoot;
    private InterpreterExecutionHook? _interpreterHook;
    private VariateManager? _pausedInterpreterManager;
    private readonly List<VariateManager> _pausedInterpreterManagers = [];
    private readonly Dictionary<string, InterpreterFunctionMetrics> _interpreterMetrics = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _sourceLineCounts = new(StringComparer.Ordinal);

    private sealed class InterpreterFunctionMetrics
    {
        public long CallCount;
        public double TotalMilliseconds;
        public long AllocatedBytes;
    }

    private void RecordInterpreterFunctionExecution(string functionName, double elapsedMilliseconds, long allocatedBytes)
    {
        lock (_stateLock)
        {
            if (!_interpreterMetrics.TryGetValue(functionName, out var metrics))
            {
                metrics = new InterpreterFunctionMetrics();
                _interpreterMetrics[functionName] = metrics;
            }

            metrics.CallCount++;
            metrics.TotalMilliseconds += elapsedMilliseconds;
            metrics.AllocatedBytes += Math.Max(0, allocatedBytes);
        }
    }

    private List<KeyValuePair<string, InterpreterFunctionMetrics>> EnabledInterpreterFunctionMetrics()
    {
        lock (_stateLock)
        {
            return _interpreterMetrics
                .Where(pair => pair.Value.AllocatedBytes > 0)
                .OrderByDescending(pair => pair.Value.AllocatedBytes)
                .ToList();
        }
    }

    private bool LineExists(string path, int line)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        if (!_sourceLineCounts.TryGetValue(path, out var count))
        {
            try
            {
                count = File.ReadLines(path).Count();
            }
            catch
            {
                count = 0;
            }

            _sourceLineCounts[path] = count;
        }

        return line >= 1 && line <= count;
    }

    private void StartInterpreterSession(string fullProgramPath, string sourceText)
    {
        var manager = new VariateManager
        {
            StandardLibraries = _standardLibraries,
            Path = fullProgramPath
        };
        manager.LangInfo ??= Apis.ReadJson();
        var interpreterHost = new DebugInterpreterHost(manager);
        manager.Interpreter = interpreterHost;
        TypeChecker.Initialize(manager);
        manager.Set(new LangId("Task"), TaskClassLangValue.GetInstance());
        manager.Set(new LangId("Thread"), ThreadClassLangValue.GetInstance());
        manager.Set(new LangId("TaskScheduler"), TaskSchedulerClassLangValue.GetInstance());
        manager.Set(new LangId("CancellationTokenSource"), CancellationTokenSourceConstructor.GetInstance());
        manager.Set(new LangId("TaskCompletionSource"), TaskCompletionSourceConstructor.GetInstance());
        manager.Set(new LangId("Assert"), AssertClassLangValue.GetInstance());
        manager.Set(new LangId("TestRunner"), TestRunnerClassLangValue.GetInstance());
        manager.Set(new LangId("Mock"), MockLibClassLangValue.GetInstance());

        var root = BuildInterpreterAst(sourceText, fullProgramPath);

        lock (_stateLock)
        {
            _interpreterManager = manager;
            _interpreterRoot = root;
            _interpreterHook = _noDebug
                ? null
                : new InterpreterExecutionHook(this, _stopOnEntry);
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
        catch (Exception ex) when (!_abortRequested)
        {
            _testRunRecorder?.MarkFailure(ex.Message);
            _testRunRecorder?.Dispose();
            _testRunRecorder = null;
            if (_stopOnUncaughtExceptions && !_noDebug && _interpreterHook is { } hook)
            {
                lock (_stateLock)
                {
                    _pausedExceptionDescription = ex.Message;
                    _pausedExceptionType = ex.GetType().Name;
                }

                var position = hook.LastPosition ?? new SourcePosition(1, 1);
                PauseInterpreter(position, hook.CurrentFunctionName, manager, "exception");
            }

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
                _pausedInterpreterManager = null;
                _pausedInterpreterManagers.Clear();
            }
        }
    }

    private void ConfigureTestRunRecorder(string fullProgramPath, string sourceText, JsonObject? args)
    {
        var filtersNode = args?["testFilter"];
        var eventsPath = args?["testEvents"]?.GetValue<string>();
        var runId = args?["testRunId"]?.GetValue<string>();
        var filters = new List<string>();
        if (filtersNode is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is JsonValue value && value.TryGetValue<string>(out var filter) && !string.IsNullOrWhiteSpace(filter))
                {
                    filters.Add(filter);
                }
            }
        }
        else if (filtersNode is JsonValue single && single.TryGetValue<string>(out var singleFilter) &&
                 !string.IsNullOrWhiteSpace(singleFilter))
        {
            filters.Add(singleFilter);
        }

        if (filters.Count == 0 && string.IsNullOrWhiteSpace(eventsPath) && string.IsNullOrWhiteSpace(runId))
        {
            return;
        }

        _testRunRecorder?.Dispose();
        var projectRoot = FindTestProjectRoot(fullProgramPath);
        var relativePath = projectRoot is not null
            ? Path.GetRelativePath(projectRoot, fullProgramPath).Replace('\\', '/')
            : Path.GetFileName(fullProgramPath);
        _testRunRecorder = new TestRunRecorder(
            relativePath,
            sourceText,
            string.IsNullOrWhiteSpace(runId) ? Guid.NewGuid().ToString("N") : runId!,
            filters,
            eventsPath);
    }

    private static string? FindTestProjectRoot(string filePath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        for (var i = 0; i < 12 && !string.IsNullOrEmpty(directory); i++)
        {
            if (File.Exists(Path.Combine(directory, "o8package.json")))
            {
                return directory;
            }

            var parent = Directory.GetParent(directory)?.FullName;
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, directory, StringComparison.Ordinal))
            {
                break;
            }

            directory = parent;
        }

        return null;
    }

    private void PauseInterpreter(SourcePosition position, string functionName, VariateManager manager, string reason, string? sourcePath = null)
    {
        if (_abortRequested)
        {
            throw new DapAbortException();
        }

        var hook = _interpreterHook;
        var frames = new List<PausedFrameSnapshot>();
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
            frames.Add(new PausedFrameSnapshot
            {
                FrameId = i + 1,
                FunctionName = frame.Name,
                SourcePath = NormalizePath(isTop
                    ? sourcePath ?? (frame.Position.FileName is { Length: > 0 } topFile ? topFile : _programPath ?? string.Empty)
                    : frame.Position.FileName is { Length: > 0 } file ? file : _programPath ?? string.Empty),
                InstructionPointerReference = $"{frame.Name}@{Math.Max(1, isTop ? position.Line : frame.Position.Line)}",
                Line = Math.Max(1, isTop ? position.Line : frame.Position.Line),
                Column = Math.Max(1, (isTop ? position.Column : frame.Position.Column)),
                Locals = locals
            });
        }

        var globals = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in manager.GetGlobalVariablesSnapshot())
        {
            globals[name] = value;
        }

        var snapshot = new PausedSnapshot
        {
            Frames = frames,
            Globals = globals
        };

        lock (_stateLock)
        {
            _pausedSnapshot = snapshot;
            _pausedTopLine = Math.Max(1, position.Line);
            _pausedInterpreterManager = manager;
            _pausedInterpreterManagers.Clear();
            _pausedInterpreterManagers.AddRange(pausedManagers);
            _resumeGate.Reset();
        }

        SendEvent("stopped", new JsonObject
        {
            ["reason"] = reason,
            ["threadId"] = MainThreadId,
            ["allThreadsStopped"] = true
        });

        _resumeGate.Wait();

        lock (_stateLock)
        {
            _pausedSnapshot = null;
            _pausedInterpreterManager = null;
            _pausedInterpreterManagers.Clear();
        }

        if (_abortRequested)
        {
            throw new DapAbortException();
        }
    }

    private VariateManager? GetInterpreterManagerForFrame(int? frameId)
    {
        lock (_stateLock)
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

    private sealed class InterpreterFrame(string name, SourcePosition position, VariateManager? manager)
    {
        public string Name { get; } = name;

        /// <summary>该帧当前执行到的语句位置（随语句推进更新）。</summary>
        public SourcePosition Position { get; set; } = position;

        /// <summary>进入该帧时调用者的管理器，用于推断各帧作用域。</summary>
        public VariateManager? Manager { get; } = manager;
    }

    private enum InterpreterStepKind
    {
        None,
        Into,
        Over,
        Out
    }

    private sealed class InterpreterExecutionHook(
        VmDapServer server,
        bool pauseOnEntry) : IDebugExecutionHook
    {
        private readonly List<InterpreterFrame> _frames = [];
        private readonly Dictionary<string, int> _hitCounts = new(StringComparer.Ordinal);
        private InterpreterStepKind _step;
        private int _stepDepth;
        private bool _entryPending = pauseOnEntry;
        private string _pauseReason = "step";

        public SourcePosition? LastPosition { get; private set; }

        public string CurrentFunctionName => _frames.Count > 0 ? _frames[^1].Name : "main";

        public IReadOnlyList<InterpreterFrame> SnapshotFrames() => [.. _frames];

        public void RequestStep(InterpreterStepKind kind)
        {
            _step = kind;
            _stepDepth = _frames.Count;
            _pauseReason = "step";
        }

        public void RequestPause()
        {
            _step = InterpreterStepKind.Into;
            _stepDepth = _frames.Count;
            _pauseReason = "pause";
        }

        public bool ShouldPauseBeforeStatement(OldStatement statement, VariateManager currentManager, string filePath, string? functionName)
        {
            if (server._abortRequested)
            {
                throw new DapAbortException();
            }

            var position = statement.Position;
            LastPosition = position;
            if (_frames.Count > 0)
            {
                // 调用栈展示每一帧“当前执行到哪一行”，而不是它的入口调用点。
                _frames[^1].Position = position;
            }

            var reason = "breakpoint";
            var shouldPause = false;

            if (_entryPending)
            {
                _entryPending = false;
                shouldPause = true;
                reason = "entry";
            }

            if (!shouldPause && TryGetBreakpoint(filePath, position.Line, out var breakpoint) &&
                EvaluateCondition(breakpoint.Condition, currentManager))
            {
                var key = $"{NormalizeHookPath(filePath)}:{position.Line}";
                _hitCounts.TryGetValue(key, out var count);
                count++;
                _hitCounts[key] = count;

                if (MatchHitCondition(breakpoint.HitCondition, count))
                {
                    if (string.IsNullOrEmpty(breakpoint.LogMessage))
                    {
                        shouldPause = true;
                        reason = "breakpoint";
                    }
                    else
                    {
                        server.SendOutputEvent("console", FormatLogMessage(breakpoint.LogMessage, currentManager) + "\n");
                    }
                }
            }

            if (!shouldPause && _step != InterpreterStepKind.None)
            {
                var depth = _frames.Count;
                var hitStep = _step switch
                {
                    InterpreterStepKind.Into => true,
                    InterpreterStepKind.Over => depth <= _stepDepth,
                    InterpreterStepKind.Out => depth < _stepDepth,
                    _ => false
                };

                if (hitStep)
                {
                    _step = InterpreterStepKind.None;
                    shouldPause = true;
                    reason = _pauseReason;
                }
            }

            if (!shouldPause)
            {
                return true;
            }

            var name = functionName
                       ?? (_frames.Count > 0 ? _frames[^1].Name : "main");
            server.PauseInterpreter(position, name, currentManager, reason, filePath);
            return true;
        }

        public bool OnFunctionEnter(string functionName, SourcePosition position, VariateManager currentManager)
        {
            if (position.Line <= 0 && LastPosition is { } lastPosition)
            {
                // 部分调用节点的位置是默认值，退回当前语句位置，避免调用栈显示 1:1。
                position = lastPosition;
            }

            LastPosition = position;
            _frames.Add(new InterpreterFrame(functionName, position, currentManager));

            if (server._noDebug)
            {
                return true;
            }

            List<PendingFunctionBreakpoint> functionBreakpoints;
            lock (server._stateLock)
            {
                functionBreakpoints = [.. server._functionBreakpoints];
            }

            var matched = functionBreakpoints.FirstOrDefault(bp =>
                string.Equals(bp.Name, functionName, StringComparison.Ordinal));
            if (matched is not null && EvaluateCondition(matched.Condition, currentManager))
            {
                server.PauseInterpreter(position, functionName, currentManager, "breakpoint");
            }

            return true;
        }

        public void OnFunctionExit(string functionName)
        {
            if (_frames.Count > 0)
            {
                _frames.RemoveAt(_frames.Count - 1);
            }
        }

        public void RecordFunctionExecution(string functionName, long elapsedTicks, long allocatedBytes)
        {
            var elapsedMs = elapsedTicks * 1000.0 / DevTools.Stopwatch.Frequency;
            server.RecordInterpreterFunctionExecution(functionName, elapsedMs, allocatedBytes);
        }

        private bool TryGetBreakpoint(string filePath, int line, [NotNullWhen(true)] out PendingLineBreakpoint? breakpoint)
        {
            var normalized = NormalizeHookPath(filePath);
            lock (server._stateLock)
            {
                // 只按当前执行文件精确匹配：不能回退到主程序断点表，
                // 否则 import 的模块会命中主程序同号行而产生跨文件误停。
                if (server._lineBreakpoints.TryGetValue(normalized, out var list))
                {
                    foreach (var item in list)
                    {
                        if (item.Line == line)
                        {
                            breakpoint = item;
                            return true;
                        }
                    }
                }
            }

            breakpoint = null;
            return false;
        }

        private static string NormalizeHookPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            try
            {
                return Path.GetFullPath(path);
            }
            catch
            {
                return path;
            }
        }

        private bool EvaluateCondition(string? condition, VariateManager currentManager)
        {
            if (string.IsNullOrWhiteSpace(condition))
            {
                return true;
            }

            var provider = new LangValueDebugVariableProvider(currentManager);
            return DebugExpressionEvaluator.Shared.TryEvaluate(condition, provider, out var value, out _)
                   && DebugExpressionEvaluator.IsTruthy(value);
        }

        private static bool MatchHitCondition(string? hitCondition, int hitCount)
        {
            if (string.IsNullOrWhiteSpace(hitCondition))
            {
                return true;
            }

            var text = hitCondition.Trim();
            if (text.StartsWith('%') && int.TryParse(text[1..], out var modulo) && modulo > 0)
            {
                return hitCount % modulo == 0;
            }

            foreach (var (prefix, comparison) in new[]
                     {
                         (">=", 0), ("<=", 1), ("==", 2), ("!=", 3), (">", 4), ("<", 5)
                     })
            {
                if (!text.StartsWith(prefix, StringComparison.Ordinal) ||
                    !int.TryParse(text[prefix.Length..], out var target))
                {
                    continue;
                }

                return comparison switch
                {
                    0 => hitCount >= target,
                    1 => hitCount <= target,
                    2 => hitCount == target,
                    3 => hitCount != target,
                    4 => hitCount > target,
                    _ => hitCount < target
                };
            }

            return int.TryParse(text, out var exact) && hitCount == exact;
        }

        private static string FormatLogMessage(string template, VariateManager currentManager)
        {
            var provider = new LangValueDebugVariableProvider(currentManager);
            return Regex.Replace(template, "\\{([^{}]+)\\}", match =>
            {
                return DebugExpressionEvaluator.Shared.TryEvaluate(match.Groups[1].Value, provider, out var value, out _)
                    ? DebugValueAccess.Format(value)
                    : match.Value;
            });
        }
    }
}
