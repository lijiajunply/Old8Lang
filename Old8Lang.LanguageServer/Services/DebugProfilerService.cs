using Old8Lang.Debugger;
using Old8Lang.Profiler;
using Old8Lang.Interpreter;
using Old8Lang.AST.Statement;
using System.Collections.Concurrent;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 调试和性能分析服务 - 管理调试会话和性能分析会话
/// </summary>
public class DebugProfilerService
{
    private readonly ConcurrentDictionary<string, DebugSession> _debugSessions = new(DocumentUriPaths.UriComparer);
    private readonly ConcurrentDictionary<string, ProfilerSession> _profilerSessions = new(DocumentUriPaths.UriComparer);
    private readonly Dictionary<SnapshotKey, DebugVariableSnapshot> _variableSnapshots = new();
    private readonly Dictionary<(string Uri, string SessionId), SnapshotSessionState> _snapshotStates = new();
    private readonly Lock _snapshotLock = new();
    private readonly Lock _lockObject = new();

    /// <summary>
    /// 启动调试会话
    /// </summary>
    /// <param name="uri">文档 URI</param>
    /// <param name="interpreter">解释器实例</param>
    /// <param name="ast">抽象语法树</param>
    /// <returns>调试会话</returns>
    public DebugSession StartDebugSession(string uri, LangInterpreter interpreter, BlockStatement ast)
    {
        lock (_lockObject)
        {
            // 如果已存在会话,先停止
            if (_debugSessions.TryGetValue(uri, out _))
            {
                StopDebugSession(uri);
            }

            var debugger = new Debugger.Debugger();
            var debuggableInterpreter = new DebuggableInterpreter(interpreter, debugger);

            var session = new DebugSession
            {
                Uri = uri,
                Debugger = debugger,
                DebuggableInterpreter = debuggableInterpreter,
                Interpreter = interpreter,
                Ast = ast,
                StartTime = DateTime.Now
            };

            _debugSessions[uri] = session;

            // 订阅调试器事件
            debugger.StateChanged += (_, args) => session.OnStateChanged(args);
            debugger.BreakpointHit += (_, args) => session.OnBreakpointHit(args);
            debugger.ErrorOccurred += (_, args) => session.OnErrorOccurred(args);

            debugger.StartDebugging(uri);

            return session;
        }
    }

    /// <summary>
    /// 停止调试会话
    /// </summary>
    /// <param name="uri">文档 URI</param>
    public void StopDebugSession(string uri)
    {
        lock (_lockObject)
        {
            if (_debugSessions.TryRemove(uri, out var session))
            {
                session.Debugger.StopDebugging();
            }
        }
    }

    /// <summary>
    /// 获取调试会话
    /// </summary>
    /// <param name="uri">文档 URI</param>
    /// <returns>调试会话,如果不存在则返回 null</returns>
    public DebugSession? GetDebugSession(string uri)
    {
        _debugSessions.TryGetValue(uri, out var session);
        return session;
    }

    /// <summary>
    /// 启动性能分析会话
    /// </summary>
    /// <param name="uri">文档 URI</param>
    /// <param name="sessionName">会话名称</param>
    /// <param name="executionMode">执行模式(interpreter/compiler)</param>
    /// <returns>性能分析会话</returns>
    public ProfilerSession StartProfilingSession(string uri, string sessionName = "", string executionMode = "interpreter")
    {
        lock (_lockObject)
        {
            // 如果已存在会话,先停止
            if (_profilerSessions.TryGetValue(uri, out _))
            {
                StopProfilingSession(uri);
            }

            var profilerManager = new ProfilerManager();
            var sessionId = profilerManager.StartProfiling(sessionName, uri, executionMode);

            var session = new ProfilerSession
            {
                Uri = uri,
                SessionId = sessionId,
                ProfilerManager = profilerManager,
                SessionName = sessionName,
                ExecutionMode = executionMode,
                StartTime = DateTime.Now
            };

            _profilerSessions[uri] = session;

            return session;
        }
    }

    /// <summary>
    /// 停止性能分析会话
    /// </summary>
    /// <param name="uri">文档 URI</param>
    /// <returns>性能摘要</returns>
    public PerformanceSummary? StopProfilingSession(string uri)
    {
        lock (_lockObject)
        {
            if (_profilerSessions.TryRemove(uri, out var session))
            {
                try
                {
                    return session.ProfilerManager.StopProfiling();
                }
                finally
                {
                    // 释放内存采样定时器，避免语言服务器长期运行后累积未释放的 Timer。
                    session.ProfilerManager.Dispose();
                }
            }

            return null;
        }
    }

    /// <summary>
    /// 获取性能分析会话
    /// </summary>
    /// <param name="uri">文档 URI</param>
    /// <returns>性能分析会话,如果不存在则返回 null</returns>
    public ProfilerSession? GetProfilingSession(string uri)
    {
        _profilerSessions.TryGetValue(uri, out var session);
        return session;
    }

    /// <summary>
    /// 生成性能报告
    /// </summary>
    /// <param name="uri">文档 URI</param>
    /// <param name="format">报告格式</param>
    /// <returns>性能报告文本</returns>
    public string? GeneratePerformanceReport(string uri, ReportFormat format = ReportFormat.Markdown)
    {
        if (_profilerSessions.TryGetValue(uri, out var session))
        {
            return session.ProfilerManager.GenerateReport(format);
        }

        return null;
    }

    /// <summary>
    /// 更新指定文档的暂停态调试变量快照（供 Inline Values 读取）。
    /// 按会话、暂停代次和栈帧隔离；低代次或已清除代次的迟到更新会被拒绝。
    /// </summary>
    public bool UpdateVariableSnapshot(
        string uri,
        int frameId,
        int stoppedLine,
        IReadOnlyDictionary<string, string> variables,
        string? sessionId = null,
        int pauseGeneration = 0,
        int? documentVersion = null)
    {
        uri = DocumentUriPaths.Canonicalize(uri);
        var sessionKey = sessionId?.Trim() ?? "";
        var generationAware = sessionKey.Length > 0 || pauseGeneration > 0;
        var copy = new Dictionary<string, string>(variables, StringComparer.Ordinal);

        lock (_snapshotLock)
        {
            var stateKey = (uri, sessionKey);
            if (generationAware && _snapshotStates.TryGetValue(stateKey, out var state))
            {
                if (pauseGeneration < state.LatestGeneration)
                {
                    return false;
                }

                if (pauseGeneration == state.LatestGeneration && !state.Active)
                {
                    return false;
                }

                if (pauseGeneration > state.LatestGeneration)
                {
                    RemoveSessionSnapshots(uri, sessionKey);
                    state.LatestGeneration = pauseGeneration;
                    state.Active = true;
                }
            }
            else if (generationAware)
            {
                RemoveSessionSnapshots(uri, sessionKey);
                _snapshotStates[stateKey] = new SnapshotSessionState
                {
                    LatestGeneration = pauseGeneration,
                    Active = true
                };
            }
            else if (_snapshotStates.TryGetValue(stateKey, out var legacyState) && !legacyState.Active)
            {
                // 旧客户端不带代次：清除后再次推送新暂停仍应生效。
                legacyState.Active = true;
            }
            else if (!_snapshotStates.ContainsKey(stateKey))
            {
                _snapshotStates[stateKey] = new SnapshotSessionState
                {
                    LatestGeneration = 0,
                    Active = true
                };
            }

            _variableSnapshots[new SnapshotKey(uri, sessionKey, frameId)] = new DebugVariableSnapshot
            {
                Uri = uri,
                SessionId = sessionKey,
                PauseGeneration = pauseGeneration,
                DocumentVersion = documentVersion,
                FrameId = frameId,
                StoppedLine = stoppedLine,
                Variables = copy,
                UpdatedAtUtc = DateTime.UtcNow
            };
            return true;
        }
    }

    /// <summary>
    /// 清除调试变量快照。带会话标识时只清除该会话；不带会话的旧请求清除整个文档。
    /// </summary>
    public void ClearVariableSnapshot(string uri, string? sessionId = null, int? pauseGeneration = null)
    {
        uri = DocumentUriPaths.Canonicalize(uri);
        var sessionKey = sessionId?.Trim() ?? "";
        lock (_snapshotLock)
        {
            if (sessionKey.Length == 0 && sessionId == null && pauseGeneration == null)
            {
                foreach (var key in _variableSnapshots.Keys.Where(k => k.Uri == uri).ToList())
                {
                    _variableSnapshots.Remove(key);
                }

                foreach (var key in _snapshotStates.Keys.Where(k => k.Uri == uri).ToList())
                {
                    _snapshotStates.Remove(key);
                }

                return;
            }

            var stateKey = (uri, sessionKey);
            if (pauseGeneration.HasValue)
            {
                if (_snapshotStates.TryGetValue(stateKey, out var state))
                {
                    if (pauseGeneration.Value < state.LatestGeneration)
                    {
                        // 旧代次的继续事件不能清除新暂停的快照。
                        return;
                    }

                    RemoveSessionSnapshots(uri, sessionKey);
                    state.LatestGeneration = pauseGeneration.Value;
                    state.Active = false;
                }
                else
                {
                    RemoveSessionSnapshots(uri, sessionKey);
                    _snapshotStates[stateKey] = new SnapshotSessionState
                    {
                        LatestGeneration = pauseGeneration.Value,
                        Active = false
                    };
                }
            }
            else if (_snapshotStates.TryGetValue(stateKey, out var state))
            {
                RemoveSessionSnapshots(uri, sessionKey);
                // 未带代次的继续请求：使当前代次失效，并抬高代次阻止旧响应回流。
                state.LatestGeneration++;
                state.Active = false;
            }
            else
            {
                RemoveSessionSnapshots(uri, sessionKey);
                _snapshotStates[stateKey] = new SnapshotSessionState
                {
                    LatestGeneration = 1,
                    Active = false
                };
            }
        }
    }

    /// <summary>
    /// 获取指定文档的调试变量快照；仅在会话、暂停代次、栈帧和文档版本可唯一确定时返回，
    /// 否则返回 null（上层据此隐藏行内值）。无外部快照时回退到 LSP 调试会话当前栈帧。
    /// </summary>
    public DebugVariableSnapshot? GetVariableSnapshot(
        string uri,
        int? frameId = null,
        string? sessionId = null,
        int? pauseGeneration = null,
        int? documentVersion = null)
    {
        uri = DocumentUriPaths.Canonicalize(uri);
        lock (_snapshotLock)
        {
            var activeSnapshots = new List<DebugVariableSnapshot>();
            foreach (var snapshot in _variableSnapshots.Values)
            {
                if (!string.Equals(snapshot.Uri, uri, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!_snapshotStates.TryGetValue((uri, snapshot.SessionId), out var state) ||
                    !state.Active ||
                    (snapshot.SessionId.Length > 0 || snapshot.PauseGeneration > 0) &&
                    snapshot.PauseGeneration != state.LatestGeneration)
                {
                    continue;
                }

                activeSnapshots.Add(snapshot);
            }

            if (activeSnapshots.Count > 0)
            {
                var filtered = activeSnapshots.Where(snapshot =>
                {
                    if (!string.IsNullOrWhiteSpace(sessionId) &&
                        !string.Equals(snapshot.SessionId, sessionId.Trim(), StringComparison.Ordinal))
                    {
                        return false;
                    }

                    if (pauseGeneration.HasValue && snapshot.PauseGeneration != pauseGeneration.Value)
                    {
                        return false;
                    }

                    if (documentVersion.HasValue &&
                        snapshot.DocumentVersion.HasValue &&
                        snapshot.DocumentVersion.Value != documentVersion.Value)
                    {
                        return false;
                    }

                    return true;
                }).ToList();

                if (frameId is > 0)
                {
                    filtered = [.. filtered.Where(snapshot => snapshot.FrameId == frameId.Value)];
                }
                else if (filtered.Select(snapshot => snapshot.FrameId).Distinct().Count() > 1)
                {
                    // 未指定帧且存在多个帧快照时无法唯一确定，隐藏行内值。
                    return null;
                }

                return filtered.Count == 1 ? filtered[0] : null;
            }
        }

        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            // 指定会话但没有可用外部快照时，不混用服务端调试会话的变量。
            return null;
        }

        if (_debugSessions.TryGetValue(uri, out var session))
        {
            var frame = session.Debugger.CallStack.CurrentFrame;
            if (frame != null && frame.LocalVariables.Count > 0)
            {
                return new DebugVariableSnapshot
                {
                    Uri = uri,
                    SessionId = "",
                    PauseGeneration = 0,
                    FrameId = frameId is > 0 ? frameId.Value : 1,
                    StoppedLine = Math.Max(0, frame.Line - 1),
                    Variables = new Dictionary<string, string>(frame.LocalVariables, StringComparer.Ordinal),
                    UpdatedAtUtc = DateTime.UtcNow
                };
            }
        }

        return null;
    }

    private void RemoveSessionSnapshots(string uri, string sessionKey)
    {
        foreach (var key in _variableSnapshots.Keys
                     .Where(k => k.Uri == uri && string.Equals(k.SessionId, sessionKey, StringComparison.Ordinal))
                     .ToList())
        {
            _variableSnapshots.Remove(key);
        }
    }

    private readonly record struct SnapshotKey(string Uri, string SessionId, int FrameId);

    private sealed class SnapshotSessionState
    {
        public int LatestGeneration { get; set; }
        public bool Active { get; set; }
    }

    /// <summary>
    /// 清除所有会话
    /// </summary>
    public void ClearAllSessions()
    {
        lock (_lockObject)
        {
            foreach (var uri in _debugSessions.Keys.ToList())
            {
                StopDebugSession(uri);
            }

            foreach (var uri in _profilerSessions.Keys.ToList())
            {
                StopProfilingSession(uri);
            }

            lock (_snapshotLock)
            {
                _variableSnapshots.Clear();
                _snapshotStates.Clear();
            }
        }
    }
}

/// <summary>
/// 暂停态调试变量快照（由 DAP 跟踪器或调试会话写入，供 InlineValuesHandler 渲染）
/// </summary>
public sealed class DebugVariableSnapshot
{
    public required string Uri { get; init; }
    public string SessionId { get; init; } = "";
    public int PauseGeneration { get; init; }
    public int? DocumentVersion { get; init; }
    public required int FrameId { get; init; }
    public required int StoppedLine { get; init; }
    public required IReadOnlyDictionary<string, string> Variables { get; init; }
    public DateTime UpdatedAtUtc { get; init; }
}

/// <summary>
/// 调试会话
/// </summary>
public class DebugSession
{
    public required string Uri { get; init; }
    public required Debugger.Debugger Debugger { get; init; }
    public required DebuggableInterpreter DebuggableInterpreter { get; init; }
    public required LangInterpreter Interpreter { get; init; }
    public required BlockStatement Ast { get; init; }
    public DateTime StartTime { get; init; }

    // 事件队列
    private readonly Queue<DebuggerEventArgs> _eventQueue = new();
    private readonly object _eventLock = new();

    public void OnStateChanged(DebuggerEventArgs args)
    {
        lock (_eventLock)
        {
            _eventQueue.Enqueue(args);
        }
    }

    public void OnBreakpointHit(DebuggerEventArgs args)
    {
        lock (_eventLock)
        {
            _eventQueue.Enqueue(args);
        }
    }

    public void OnErrorOccurred(DebuggerEventArgs args)
    {
        lock (_eventLock)
        {
            _eventQueue.Enqueue(args);
        }
    }

    public List<DebuggerEventArgs> GetEvents()
    {
        lock (_eventLock)
        {
            var events = _eventQueue.ToList();
            _eventQueue.Clear();
            return events;
        }
    }
}

/// <summary>
/// 性能分析会话
/// </summary>
public class ProfilerSession
{
    public required string Uri { get; init; }
    public required Guid SessionId { get; init; }
    public required ProfilerManager ProfilerManager { get; init; }
    public required string SessionName { get; init; }
    public required string ExecutionMode { get; init; }
    public DateTime StartTime { get; init; }
}
