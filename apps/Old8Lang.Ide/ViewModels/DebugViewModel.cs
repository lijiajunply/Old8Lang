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
        BreakpointState.Verified when !string.IsNullOrWhiteSpace(LogMessage) => "◆",
        BreakpointState.Verified when !string.IsNullOrWhiteSpace(Condition) || !string.IsNullOrWhiteSpace(HitCondition) => "◉",
        BreakpointState.Verified => "●",
        BreakpointState.Rejected => "▲",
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

public sealed partial class WatchItemViewModel : ViewModelBase
{
    [ObservableProperty]
    public partial string Expression { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Value { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Type { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsError { get; set; }

    [ObservableProperty]
    public partial bool HasChanged { get; set; }

    [ObservableProperty]
    public partial int VariablesReference { get; set; }
}

public sealed class VariableTreeItemViewModel
{
    public required string Name { get; init; }
    public required string Value { get; init; }
    public string? Type { get; init; }
    public int VariablesReference { get; init; }
    public bool HasChanged { get; init; }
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

    public bool HasExceptionSummary => !string.IsNullOrWhiteSpace(ExceptionSummary);

    partial void OnExceptionSummaryChanged(string value)
    {
        _ = value;
        OnPropertyChanged(nameof(HasExceptionSummary));
    }

    [ObservableProperty]
    public partial bool IsViewingHistoryFrame { get; set; }

    [ObservableProperty]
    public partial string DebugConsoleText { get; set; } = "";

    [ObservableProperty]
    public partial string DebugReplInput { get; set; } = "";

    [ObservableProperty]
    public partial string CurrentInstructionPointer { get; set; } = "";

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
    public ObservableCollection<VariableTreeItemViewModel> FlatVariables { get; } = [];
    public ObservableCollection<WatchItemViewModel> WatchItems { get; } = [];
    public ObservableCollection<IlExceptionFrame> IlExceptionFrames { get; } = [];
    public ObservableCollection<DapDisassembledInstruction> Disassembly { get; } = [];

    public DebugValueDiffTracker ValueDiffTracker { get; } = new();
    public RunToCursorTracker RunToCursorTracker { get; } = new();
    public DebugReplHistory ReplHistory { get; } = new();

    public void AppendDebugConsole(string line)
    {
        if (string.IsNullOrEmpty(line)) return;
        DebugConsoleText = string.IsNullOrEmpty(DebugConsoleText)
            ? line
            : DebugConsoleText + Environment.NewLine + line;
        if (DebugConsoleText.Length > 64_000)
        {
            DebugConsoleText = DebugConsoleText[^48_000..];
        }
    }

    public WatchItemViewModel AddWatch(string expression)
    {
        var trimmed = expression.Trim();
        var existing = WatchItems.FirstOrDefault(w => string.Equals(w.Expression, trimmed, StringComparison.Ordinal));
        if (existing is not null) return existing;
        var item = new WatchItemViewModel { Expression = trimmed, Value = "<等待求值>" };
        WatchItems.Add(item);
        return item;
    }

    public void RemoveWatch(WatchItemViewModel item) => WatchItems.Remove(item);

    public void RefreshFlatVariables()
    {
        FlatVariables.Clear();
        foreach (var scope in ScopesAndVariables)
        {
            foreach (var v in scope.Children)
            {
                FlatVariables.Add(v);
            }
        }
    }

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
