namespace Old8Lang.Ide.Core.Dap;

/// <summary>
/// 调试会话状态：
/// Idle → Starting → Running ↔ Paused → Continuing → Running / Stopping → Exited / Failed。
/// </summary>
public enum DebugSessionState
{
    Idle,
    Starting,
    Running,
    Paused,
    Continuing,
    Stopping,
    Exited,
    Failed
}

public sealed record DebugSessionSnapshot(
    long SessionId,
    DebugSessionState State,
    string TargetLabel,
    string? Detail)
{
    public bool IsActive => State is DebugSessionState.Starting
        or DebugSessionState.Running
        or DebugSessionState.Paused
        or DebugSessionState.Continuing
        or DebugSessionState.Stopping;

    public bool CanStart => State is DebugSessionState.Idle or DebugSessionState.Exited or DebugSessionState.Failed;
    public bool CanStop => State is DebugSessionState.Starting or DebugSessionState.Running or DebugSessionState.Paused or DebugSessionState.Continuing;
    public bool CanPause => State == DebugSessionState.Running;
    public bool CanContinue => State == DebugSessionState.Paused;
    public bool CanStep => State == DebugSessionState.Paused;
    public bool CanEvaluate => State == DebugSessionState.Paused;

    public string StatusSummary => State switch
    {
        DebugSessionState.Starting => $"正在启动调试：{TargetLabel}",
        DebugSessionState.Running => $"调试运行中：{TargetLabel}",
        DebugSessionState.Paused => string.IsNullOrWhiteSpace(Detail) ? $"已暂停：{TargetLabel}" : $"已暂停：{Detail}",
        DebugSessionState.Continuing => $"继续执行中：{TargetLabel}",
        DebugSessionState.Stopping => $"正在停止调试：{TargetLabel}",
        DebugSessionState.Exited => "调试会话已结束",
        DebugSessionState.Failed => string.IsNullOrWhiteSpace(Detail) ? "调试启动失败" : $"调试失败：{Detail}",
        _ => "未启动调试"
    };
}

/// <summary>
/// 单活动调试会话状态机（线程安全）：
/// 严格区分 Paused / Continuing / Running / Stopping，并按 SessionId 隔离旧会话延迟事件。
/// </summary>
public sealed class DebugSessionController
{
    private readonly Lock _gate = new();
    private long _nextSessionId;
    private DebugSessionSnapshot _snapshot = new(0, DebugSessionState.Idle, "", null);

    public event Action<DebugSessionSnapshot>? StateChanged;

    public DebugSessionSnapshot Snapshot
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
        DebugSessionSnapshot updated;
        lock (_gate)
        {
            if (!_snapshot.CanStart) return null;
            var id = ++_nextSessionId;
            updated = new DebugSessionSnapshot(id, DebugSessionState.Starting, targetLabel, null);
            _snapshot = updated;
        }

        StateChanged?.Invoke(updated);
        return updated.SessionId;
    }

    public bool TryMarkRunning(long sessionId)
    {
        DebugSessionSnapshot updated;
        lock (_gate)
        {
            if (_snapshot.SessionId != sessionId) return false;
            if (_snapshot.State is not (DebugSessionState.Starting or DebugSessionState.Continuing or DebugSessionState.Paused))
            {
                return false;
            }

            updated = _snapshot with { State = DebugSessionState.Running, Detail = null };
            _snapshot = updated;
        }

        StateChanged?.Invoke(updated);
        return true;
    }

    public bool TryMarkPaused(long sessionId, string? reasonDetail)
    {
        DebugSessionSnapshot updated;
        lock (_gate)
        {
            if (_snapshot.SessionId != sessionId) return false;
            if (_snapshot.State is not (DebugSessionState.Starting or DebugSessionState.Running or DebugSessionState.Continuing or DebugSessionState.Paused))
            {
                return false;
            }

            updated = _snapshot with { State = DebugSessionState.Paused, Detail = reasonDetail };
            _snapshot = updated;
        }

        StateChanged?.Invoke(updated);
        return true;
    }

    public bool TryBeginContinue(long sessionId)
    {
        DebugSessionSnapshot updated;
        lock (_gate)
        {
            if (_snapshot.SessionId != sessionId || !_snapshot.CanContinue) return false;
            updated = _snapshot with { State = DebugSessionState.Continuing, Detail = null };
            _snapshot = updated;
        }

        StateChanged?.Invoke(updated);
        return true;
    }

    public long? TryRequestStop()
    {
        DebugSessionSnapshot updated;
        lock (_gate)
        {
            if (!_snapshot.CanStop) return null;
            updated = _snapshot with { State = DebugSessionState.Stopping };
            _snapshot = updated;
        }

        StateChanged?.Invoke(updated);
        return updated.SessionId;
    }

    public bool CompleteExited(long sessionId)
    {
        DebugSessionSnapshot updated;
        lock (_gate)
        {
            if (_snapshot.SessionId != sessionId || !_snapshot.IsActive) return false;
            updated = _snapshot with { State = DebugSessionState.Exited, Detail = null };
            _snapshot = updated;
        }

        StateChanged?.Invoke(updated);
        return true;
    }

    public bool CompleteFailed(long sessionId, string errorMessage)
    {
        DebugSessionSnapshot updated;
        lock (_gate)
        {
            if (_snapshot.SessionId != sessionId || !_snapshot.IsActive) return false;
            updated = _snapshot with { State = DebugSessionState.Failed, Detail = errorMessage };
            _snapshot = updated;
        }

        StateChanged?.Invoke(updated);
        return true;
    }

    public bool IsCurrentSession(long sessionId)
    {
        lock (_gate)
        {
            return _snapshot.SessionId == sessionId;
        }
    }
}
