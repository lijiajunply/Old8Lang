namespace Old8Lang.Ide.Core.Runner;

/// <summary>
/// 运行会话生命周期状态：
/// Idle → Starting → Running → Stopping → Exited / Failed；
/// Exited / Failed 可再次启动。
/// </summary>
public enum ExecutionSessionState
{
    Idle,
    Starting,
    Running,
    Stopping,
    Exited,
    Failed
}

public sealed record ExecutionSessionSnapshot(
    long SessionId,
    ExecutionSessionState State,
    string TargetLabel,
    int? LastExitCode,
    string? ErrorMessage)
{
    public bool CanStart => State is ExecutionSessionState.Idle or ExecutionSessionState.Exited or ExecutionSessionState.Failed;
    public bool CanStop => State is ExecutionSessionState.Starting or ExecutionSessionState.Running;
    public bool IsActive => State is ExecutionSessionState.Starting or ExecutionSessionState.Running or ExecutionSessionState.Stopping;

    public string StatusSummary => State switch
    {
        ExecutionSessionState.Starting => $"启动中：{TargetLabel}",
        ExecutionSessionState.Running => $"运行中：{TargetLabel}",
        ExecutionSessionState.Stopping => $"正在停止：{TargetLabel}",
        ExecutionSessionState.Exited => LastExitCode.HasValue ? $"已退出 ({LastExitCode.Value})：{TargetLabel}" : $"已退出：{TargetLabel}",
        ExecutionSessionState.Failed => string.IsNullOrWhiteSpace(ErrorMessage) ? $"执行失败：{TargetLabel}" : $"执行失败：{ErrorMessage}",
        _ => "空闲"
    };
}

/// <summary>
/// 单活动运行会话控制器（线程安全）：
/// - 防止启动中/运行中/停止中连点创建重复会话；
/// - 通过单调递增 SessionId 隔离旧会话的延迟输出、退出码与失败状态；
/// - 停止操作幂等，异常或取消必能解锁到 Exited/Failed。
/// </summary>
public sealed class ExecutionSessionController
{
    private readonly Lock _gate = new();
    private long _nextSessionId;
    private ExecutionSessionSnapshot _snapshot = new(0, ExecutionSessionState.Idle, "", null, null);

    public event Action<ExecutionSessionSnapshot>? StateChanged;

    public ExecutionSessionSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return _snapshot;
            }
        }
    }

    public long? TryBeginStart(string targetLabel)
    {
        ExecutionSessionSnapshot updated;
        lock (_gate)
        {
            if (!_snapshot.CanStart)
            {
                return null;
            }

            var id = ++_nextSessionId;
            updated = new ExecutionSessionSnapshot(id, ExecutionSessionState.Starting, targetLabel, null, null);
            _snapshot = updated;
        }

        StateChanged?.Invoke(updated);
        return updated.SessionId;
    }

    public bool TryMarkRunning(long sessionId)
    {
        ExecutionSessionSnapshot updated;
        lock (_gate)
        {
            if (_snapshot.SessionId != sessionId || _snapshot.State != ExecutionSessionState.Starting)
            {
                return false;
            }

            updated = _snapshot with { State = ExecutionSessionState.Running };
            _snapshot = updated;
        }

        StateChanged?.Invoke(updated);
        return true;
    }

    /// <summary>请求停止当前活动会话；已停止或正在停止时幂等返回 null。</summary>
    public long? TryRequestStop()
    {
        ExecutionSessionSnapshot updated;
        lock (_gate)
        {
            if (!_snapshot.CanStop)
            {
                return null;
            }

            updated = _snapshot with { State = ExecutionSessionState.Stopping };
            _snapshot = updated;
        }

        StateChanged?.Invoke(updated);
        return updated.SessionId;
    }

    public bool TryAcceptOutput(long sessionId)
    {
        lock (_gate)
        {
            return _snapshot.SessionId == sessionId && _snapshot.IsActive;
        }
    }

    public bool IsCurrentSession(long sessionId)
    {
        lock (_gate)
        {
            return _snapshot.SessionId == sessionId;
        }
    }

    public bool CompleteExited(long sessionId, int? exitCode)
    {
        ExecutionSessionSnapshot updated;
        lock (_gate)
        {
            if (_snapshot.SessionId != sessionId || !_snapshot.IsActive)
            {
                return false;
            }

            updated = _snapshot with
            {
                State = ExecutionSessionState.Exited,
                LastExitCode = exitCode,
                ErrorMessage = null
            };
            _snapshot = updated;
        }

        StateChanged?.Invoke(updated);
        return true;
    }

    public bool CompleteFailed(long sessionId, string errorMessage)
    {
        ExecutionSessionSnapshot updated;
        lock (_gate)
        {
            if (_snapshot.SessionId != sessionId || !_snapshot.IsActive)
            {
                return false;
            }

            updated = _snapshot with
            {
                State = ExecutionSessionState.Failed,
                LastExitCode = null,
                ErrorMessage = errorMessage
            };
            _snapshot = updated;
        }

        StateChanged?.Invoke(updated);
        return true;
    }
}
