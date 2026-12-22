using System.Collections.Specialized;
using System.ComponentModel;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>断点编辑编排所需的宿主提示回调。</summary>
public interface IBreakpointEditHost
{
    string StatusBarMessage { get; set; }
    void NotifyEditorDecorationsChanged();
}

/// <summary>
/// 断点增删改编排：切换/启用/移除/批量操作/高级条件编辑，以及断点项属性变更后的验证状态重置与 DAP 同步。
/// </summary>
public sealed class BreakpointEditService
{
    private readonly DapClient _dapClient;
    private readonly DebugSessionSyncService _debugSessionSync;
    private readonly DebugSessionViewModel _debugSession;
    private readonly IBreakpointEditHost _host;
    private bool _applyingBreakpointAdvancedEdit;

    public BreakpointEditService(
        DapClient dapClient,
        DebugSessionSyncService debugSessionSync,
        DebugSessionViewModel debugSession,
        IBreakpointEditHost host)
    {
        _dapClient = dapClient;
        _debugSessionSync = debugSessionSync;
        _debugSession = debugSession;
        _host = host;
        _debugSession.Debug.Breakpoints.CollectionChanged += OnBreakpointCollectionChanged;
    }

    private IList<BreakpointItemViewModel> Breakpoints => _debugSession.Debug.Breakpoints;

    public async Task ToggleBreakpointAsync(string filePath, int line)
    {
        if (line < 1 || !DocumentClassifier.IsOld8Source(filePath)) return;
        var existing = Breakpoints.FirstOrDefault(b =>
            string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase) && b.Line == line);
        if (existing is not null)
        {
            await RemoveBreakpointAsync(filePath, line);
            return;
        }

        Breakpoints.Add(new BreakpointItemViewModel
        {
            FilePath = filePath,
            Line = line,
            State = BreakpointState.Pending
        });

        if (_dapClient.IsConnected)
        {
            await _debugSessionSync.SyncBreakpointsAfterEditAsync(filePath);
        }

        _host.NotifyEditorDecorationsChanged();
    }

    public async Task SetBreakpointEnabledAsync(string filePath, int line, bool enabled)
    {
        var breakpoint = Breakpoints.FirstOrDefault(b =>
            string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase) && b.Line == line);
        if (breakpoint is null || breakpoint.Enabled == enabled) return;

        // Enabled 的属性通知统一负责重置验证状态并排队同步；这里等待同一路径完成，
        // 串行协调器会合并本次变更，不会重复向调试适配器发送。
        breakpoint.Enabled = enabled;
        if (_dapClient.IsConnected) await _debugSessionSync.SyncBreakpointsAfterEditAsync(filePath);
        _host.NotifyEditorDecorationsChanged();
    }

    public async Task RemoveBreakpointAsync(string filePath, int line)
    {
        var breakpoint = Breakpoints.FirstOrDefault(b =>
            string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase) && b.Line == line);
        if (breakpoint is null) return;

        Breakpoints.Remove(breakpoint);
        if (_dapClient.IsConnected) await _debugSessionSync.SyncBreakpointsAfterEditAsync(filePath);
        _host.NotifyEditorDecorationsChanged();
    }

    public async Task SetAllBreakpointsEnabledAsync(bool enabled)
    {
        var affected = Breakpoints.Where(b => b.Enabled != enabled).ToArray();
        if (affected.Length == 0) return;

        foreach (var breakpoint in affected)
        {
            breakpoint.Enabled = enabled;
        }

        if (_dapClient.IsConnected) await _debugSessionSync.SyncAllBreakpointsToDapAsync();
        _host.NotifyEditorDecorationsChanged();
    }

    public async Task RemoveAllBreakpointsAsync()
    {
        if (Breakpoints.Count == 0) return;
        var affectedFiles = Breakpoints
            .Select(b => b.FilePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Breakpoints.Clear();
        if (_dapClient.IsConnected)
        {
            foreach (var filePath in affectedFiles)
            {
                await _debugSessionSync.SyncFileBreakpointsToDapAsync(filePath);
            }
        }

        _host.NotifyEditorDecorationsChanged();
    }

    public async Task<bool> ApplyBreakpointAdvancedEditAsync(
        BreakpointItemViewModel breakpoint,
        BreakpointAdvancedEdit edit)
    {
        if (!BreakpointEditRules.TryValidate(edit.Condition, edit.HitCondition, edit.LogMessage, out var error))
        {
            _host.StatusBarMessage = error ?? "断点条件无效。";
            return false;
        }

        var condition = BreakpointEditRules.NormalizeOptional(edit.Condition);
        var hitCondition = BreakpointEditRules.NormalizeOptional(edit.HitCondition);
        var logMessage = BreakpointEditRules.NormalizeOptional(edit.LogMessage);
        var capabilities = _dapClient.Capabilities;
        foreach (var (value, field) in new[]
                 {
                     (condition, BreakpointAdvancedField.Condition),
                     (hitCondition, BreakpointAdvancedField.HitCondition),
                     (logMessage, BreakpointAdvancedField.LogMessage)
                 })
        {
            if (value is not null && !BreakpointEditRules.CanEdit(capabilities, field))
            {
                _host.StatusBarMessage = BreakpointEditRules.DisabledReason(capabilities, field);
                return false;
            }
        }

        if (breakpoint.Condition == condition &&
            breakpoint.HitCondition == hitCondition &&
            breakpoint.LogMessage == logMessage)
        {
            return true;
        }

        _applyingBreakpointAdvancedEdit = true;
        try
        {
            breakpoint.Condition = condition;
            breakpoint.HitCondition = hitCondition;
            breakpoint.LogMessage = logMessage;
        }
        finally
        {
            _applyingBreakpointAdvancedEdit = false;
        }

        breakpoint.State = BreakpointState.Pending;
        breakpoint.ActualLine = null;
        breakpoint.StatusMessage = null;
        _host.NotifyEditorDecorationsChanged();
        if (_dapClient.IsConnected)
        {
            await _debugSessionSync.SyncBreakpointsAfterEditAsync(breakpoint.FilePath);
        }

        return true;
    }

    private void OnBreakpointCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (BreakpointItemViewModel breakpoint in e.OldItems)
                breakpoint.PropertyChanged -= OnBreakpointPropertyChanged;
        if (e.NewItems is not null)
            foreach (BreakpointItemViewModel breakpoint in e.NewItems)
                breakpoint.PropertyChanged += OnBreakpointPropertyChanged;
    }

    private void OnBreakpointPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_applyingBreakpointAdvancedEdit)
        {
            return;
        }

        if (sender is not BreakpointItemViewModel breakpoint ||
            e.PropertyName is not (nameof(BreakpointItemViewModel.Enabled) or
                nameof(BreakpointItemViewModel.Condition) or
                nameof(BreakpointItemViewModel.HitCondition) or
                nameof(BreakpointItemViewModel.LogMessage))) return;

        breakpoint.State = BreakpointState.Pending;
        breakpoint.ActualLine = null;
        breakpoint.StatusMessage = null;
        _host.NotifyEditorDecorationsChanged();
        if (_dapClient.IsConnected) _ = _debugSessionSync.SyncBreakpointsAfterEditAsync(breakpoint.FilePath);
    }
}
