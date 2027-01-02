using System.Text.RegularExpressions;
using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.Debugging;
using DevTools = System.Diagnostics;

namespace Old8Lang.Interpreter.Dap;

/// <summary>
/// 解释执行调试钩子：语句前断点/条件/日志点/单步判断，函数帧栈维护与性能记录。
/// </summary>
internal sealed class InterpreterExecutionHook(
    InterpreterDapSessionBackend server,
    bool pauseOnEntry) : IDebugExecutionHook
{
    private readonly Lock _sync = new();
    private readonly List<InterpreterFrame> _frames = [];
    private readonly Dictionary<string, int> _hitCounts = new(StringComparer.Ordinal);
    private InterpreterStepKind _step;
    private int _stepDepth;
    private bool _entryPending = pauseOnEntry;
    private string _pauseReason = "step";
    private SourcePosition? _lastPosition;

    public SourcePosition? LastPosition
    {
        get
        {
            lock (_sync)
            {
                return _lastPosition;
            }
        }
        private set
        {
            lock (_sync)
            {
                _lastPosition = value;
            }
        }
    }

    public string CurrentFunctionName
    {
        get
        {
            lock (_sync)
            {
                return _frames.Count > 0 ? _frames[^1].Name : "main";
            }
        }
    }

    public IReadOnlyList<InterpreterFrame> SnapshotFrames()
    {
        lock (_sync)
        {
            return [.. _frames];
        }
    }

    public void RequestStep(InterpreterStepKind kind)
    {
        lock (_sync)
        {
            _step = kind;
            _stepDepth = _frames.Count;
            _pauseReason = "step";
        }
    }

    public void RequestPause()
    {
        lock (_sync)
        {
            _step = InterpreterStepKind.Into;
            _stepDepth = _frames.Count;
            _pauseReason = "pause";
        }
    }

    public bool ShouldPauseBeforeStatement(OldStatement statement, VariateManager currentManager,
        string filePath, string? functionName)
    {
        if (server.AbortRequestedFlag)
        {
            throw new DapAbortException();
        }

        var position = statement.Position;
        var hasBreakpoint = server.TryGetBreakpointFromHook(filePath, position.Line, out var breakpoint);
        var breakpointConditionMet = hasBreakpoint && EvaluateCondition(breakpoint.Condition, currentManager);
        var key = $"{NormalizeHookPath(filePath)}:{position.Line}";

        string? pauseReason = null;
        var shouldPause = false;
        var logMessage = (string?)null;
        lock (_sync)
        {
            _lastPosition = position;
            if (_frames.Count > 0)
            {
                // 调用栈展示每一帧“当前执行到哪一行”，而不是它的入口调用点。
                _frames[^1].Position = position;
            }

            if (_entryPending)
            {
                _entryPending = false;
                shouldPause = true;
                pauseReason = "entry";
            }

            if (!shouldPause && breakpointConditionMet)
            {
                _hitCounts.TryGetValue(key, out var count);
                count++;
                _hitCounts[key] = count;

                if (MatchHitCondition(breakpoint.HitCondition, count))
                {
                    if (string.IsNullOrEmpty(breakpoint.LogMessage))
                    {
                        shouldPause = true;
                        pauseReason = "breakpoint";
                    }
                    else
                    {
                        logMessage = FormatLogMessage(breakpoint.LogMessage, currentManager);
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
                    pauseReason = _pauseReason;
                }
            }
        }

        if (logMessage is not null)
        {
            server.ProtocolSink.SendOutputEvent("console", logMessage + "\n");
        }

        if (!shouldPause)
        {
            return true;
        }

        var name = functionName ?? CurrentFunctionName;
        server.PauseInterpreter(position, name, currentManager, pauseReason ?? "breakpoint", filePath);
        return true;
    }

    public bool OnFunctionEnter(string functionName, SourcePosition position, VariateManager currentManager)
    {
        if (position.Line <= 0 && LastPosition is { } lastPosition)
        {
            // 部分调用节点的位置是默认值，退回当前语句位置，避免调用栈显示 1:1。
            position = lastPosition;
        }

        lock (_sync)
        {
            _lastPosition = position;
            _frames.Add(new InterpreterFrame(functionName, position, currentManager));
        }

        if (server.NoDebugFlag)
        {
            return true;
        }

        var functionBreakpoints = server.SnapshotFunctionBreakpointsFromHook();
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
        _ = functionName;
        lock (_sync)
        {
            if (_frames.Count > 0)
            {
                _frames.RemoveAt(_frames.Count - 1);
            }
        }
    }

    public void RecordFunctionExecution(string functionName, long elapsedTicks, long allocatedBytes)
    {
        var elapsedMs = elapsedTicks * 1000.0 / DevTools.Stopwatch.Frequency;
        server.RecordInterpreterFunctionExecution(functionName, elapsedMs, allocatedBytes);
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
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException
                                                      or ArgumentException or NotSupportedException
                                                      or System.Security.SecurityException or ObjectDisposedException)
        {
            return path;
        }
    }

    private static bool EvaluateCondition(string? condition, VariateManager currentManager)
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

internal sealed class InterpreterFrame(string name, SourcePosition position, VariateManager? manager)
{
    public string Name { get; } = name;

    /// <summary>该帧当前执行到的语句位置（随语句推进更新）。</summary>
    public SourcePosition Position { get; set; } = position;

    /// <summary>进入该帧时调用者的管理器，用于推断各帧作用域。</summary>
    public VariateManager? Manager { get; } = manager;
}

internal enum InterpreterStepKind
{
    None,
    Into,
    Over,
    Out
}
