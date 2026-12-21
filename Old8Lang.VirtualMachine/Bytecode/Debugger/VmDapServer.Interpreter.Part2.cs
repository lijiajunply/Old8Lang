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

/// <summary>Partial implementation split from VmDapServer.Interpreter.</summary>
public sealed partial class VmDapServer
{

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
