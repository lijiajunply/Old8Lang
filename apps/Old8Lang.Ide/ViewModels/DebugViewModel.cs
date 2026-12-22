using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Old8Lang.Ide.Core.Dap;

namespace Old8Lang.Ide.ViewModels;

public enum BreakpointState
{
    Pending,
    Verified,
    Rejected
}

public sealed partial class BreakpointItemViewModel : ViewModelBase
{
    [ObservableProperty]
    public partial string FilePath { get; set; } = string.Empty;

    public string FileName => Path.GetFileName(FilePath);

    [ObservableProperty]
    public partial int Line { get; set; }

    [ObservableProperty]
    public partial bool Enabled { get; set; } = true;

    [ObservableProperty]
    public partial bool Verified { get; set; }

    [ObservableProperty]
    public partial BreakpointState State { get; set; } = BreakpointState.Pending;

    [ObservableProperty]
    public partial int? ActualLine { get; set; }

    [ObservableProperty]
    public partial string? Condition { get; set; }

    [ObservableProperty]
    public partial string? HitCondition { get; set; }

    [ObservableProperty]
    public partial string? LogMessage { get; set; }

    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    public string StateGlyph => !Enabled ? "○" : State switch
    {
        BreakpointState.Verified => "●",
        BreakpointState.Rejected => "!",
        _ => "○"
    };

    public string StateDescription => !Enabled ? "已禁用" : State switch
    {
        BreakpointState.Verified => "已绑定",
        BreakpointState.Rejected => "适配器拒绝",
        _ => "待验证"
    };

    public string ToggleEnabledHeader => Enabled ? "禁用断点" : "启用断点";

    partial void OnStateChanged(BreakpointState value)
    {
        OnPropertyChanged(nameof(StateGlyph));
        OnPropertyChanged(nameof(StateDescription));
        Verified = value == BreakpointState.Verified;
    }

    partial void OnEnabledChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(StateGlyph));
        OnPropertyChanged(nameof(StateDescription));
        OnPropertyChanged(nameof(ToggleEnabledHeader));
    }

    partial void OnFilePathChanged(string value)
    {
        _ = value;
        OnPropertyChanged(nameof(FileName));
    }
}

public sealed class VariableTreeItemViewModel
{
    public required string Name { get; init; }
    public required string Value { get; init; }
    public string? Type { get; init; }
    public int VariablesReference { get; init; }
    public ObservableCollection<VariableTreeItemViewModel> Children { get; } = [];
    public string DisplayText => string.IsNullOrEmpty(Type) ? $"{Name} = {Value}" : $"{Name} ({Type}) = {Value}";
}

/// <summary>
/// DAP 调试视图模型：覆盖 D01–D08（本地启动/远程 Attach、条件/命中/Logpoint/函数/异常断点、
/// 栈帧、作用域变量、只读 Watch/REPL、反汇编与 D08 调试内联值桥接）。
/// </summary>
public partial class DebugViewModel : ViewModelBase
{
    [ObservableProperty]
    public partial bool IsDebugging { get; set; }

    [ObservableProperty]
    public partial bool IsPaused { get; set; }

    [ObservableProperty]
    public partial DebugSessionState SessionState { get; set; } = DebugSessionState.Idle;

    [ObservableProperty]
    public partial bool IsIlModeBlocked { get; set; }

    public bool CanPauseDebug => SessionState == DebugSessionState.Running;
    public bool CanContinueDebug => SessionState == DebugSessionState.Paused;
    public bool CanStepDebug => SessionState == DebugSessionState.Paused;
    public bool CanEvaluateWatch => SessionState == DebugSessionState.Paused;
    public bool CanStopDebug => SessionState is DebugSessionState.Starting
        or DebugSessionState.Running
        or DebugSessionState.Paused
        or DebugSessionState.Continuing;

    partial void OnSessionStateChanged(DebugSessionState value)
    {
        _ = value;
        OnPropertyChanged(nameof(CanPauseDebug));
        OnPropertyChanged(nameof(CanContinueDebug));
        OnPropertyChanged(nameof(CanStepDebug));
        OnPropertyChanged(nameof(CanEvaluateWatch));
        OnPropertyChanged(nameof(CanStopDebug));
    }

    public void ApplySessionSnapshot(DebugSessionSnapshot snapshot)
    {
        SessionState = snapshot.State;
        IsDebugging = snapshot.IsActive;
        IsPaused = snapshot.State == DebugSessionState.Paused;
        StatusText = snapshot.StatusSummary;
    }

    [ObservableProperty]
    public partial string DebugMode { get; set; } = "vm";

    [ObservableProperty]
    public partial bool StopOnEntry { get; set; }

    [ObservableProperty]
    public partial bool NoDebug { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "未启动调试";

    [ObservableProperty]
    public partial string RemoteHost { get; set; } = "127.0.0.1";

    [ObservableProperty]
    public partial int RemotePort { get; set; } = 4711;

    [ObservableProperty]
    public partial string RemoteAuthToken { get; set; } = "";

    [ObservableProperty]
    public partial string RemoteRootPath { get; set; } = "";

    [ObservableProperty]
    public partial string WatchExpression { get; set; } = "";

    [ObservableProperty]
    public partial string WatchResult { get; set; } = "";

    [ObservableProperty]
    public partial string FunctionBreakpointInput { get; set; } = "";

    [ObservableProperty]
    public partial string ExceptionSummary { get; set; } = "";

    [ObservableProperty]
    public partial bool SupportsDisassemble { get; set; }

    [ObservableProperty]
    public partial bool SupportsFunctionBreakpoints { get; set; }

    [ObservableProperty]
    public partial bool SupportsExceptionInfo { get; set; }

    [ObservableProperty]
    public partial DapStackFrame? SelectedFrame { get; set; }

    public int ActiveThreadId { get; set; } = 1;

    public ObservableCollection<BreakpointItemViewModel> Breakpoints { get; } = [];
    public ObservableCollection<string> FunctionBreakpoints { get; } = [];
    public ObservableCollection<DapExceptionFilter> ExceptionFilters { get; } = [];
    public ObservableCollection<DapStackFrame> CallStack { get; } = [];
    public ObservableCollection<VariableTreeItemViewModel> ScopesAndVariables { get; } = [];
    public ObservableCollection<DapDisassembledInstruction> Disassembly { get; } = [];

    public IReadOnlyList<string> AvailableDebugModes { get; } = ["vm", "interpreter"];

    public void ApplyCapabilities(DapCapabilities caps)
    {
        SupportsDisassemble = caps.SupportsDisassembleRequest;
        SupportsFunctionBreakpoints = caps.SupportsFunctionBreakpoints;
        SupportsExceptionInfo = caps.SupportsExceptionInfoRequest;
        ExceptionFilters.Clear();
        foreach (var f in caps.ExceptionBreakpointFilters)
        {
            ExceptionFilters.Add(f);
        }
    }

    public void ClearRuntimeState()
    {
        IsPaused = false;
        CallStack.Clear();
        ScopesAndVariables.Clear();
        Disassembly.Clear();
        ExceptionSummary = "";
        SelectedFrame = null;
    }

    public void ResetSession()
    {
        SessionState = DebugSessionState.Idle;
        IsDebugging = false;
        ClearRuntimeState();
        StatusText = "调试会话已结束";
    }
}
