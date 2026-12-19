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
    private string _filePath = string.Empty;

    public string FileName => Path.GetFileName(FilePath);

    [ObservableProperty]
    private int _line;

    [ObservableProperty]
    private bool _enabled = true;

    [ObservableProperty]
    private bool _verified;

    [ObservableProperty]
    private BreakpointState _state = BreakpointState.Pending;

    [ObservableProperty]
    private int? _actualLine;

    [ObservableProperty]
    private string? _condition;

    [ObservableProperty]
    private string? _hitCondition;

    [ObservableProperty]
    private string? _logMessage;

    [ObservableProperty]
    private string? _statusMessage;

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
        OnPropertyChanged(nameof(StateGlyph));
        OnPropertyChanged(nameof(StateDescription));
        OnPropertyChanged(nameof(ToggleEnabledHeader));
    }

    partial void OnFilePathChanged(string value)
    {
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
    private bool _isDebugging;

    [ObservableProperty]
    private bool _isPaused;

    [ObservableProperty]
    private DebugSessionState _sessionState = DebugSessionState.Idle;

    [ObservableProperty]
    private bool _isIlModeBlocked;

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
    private string _debugMode = "vm";

    [ObservableProperty]
    private bool _stopOnEntry;

    [ObservableProperty]
    private bool _noDebug;

    [ObservableProperty]
    private string _statusText = "未启动调试";

    [ObservableProperty]
    private string _remoteHost = "127.0.0.1";

    [ObservableProperty]
    private int _remotePort = 4711;

    [ObservableProperty]
    private string _remoteAuthToken = "";

    [ObservableProperty]
    private string _remoteRootPath = "";

    [ObservableProperty]
    private string _watchExpression = "";

    [ObservableProperty]
    private string _watchResult = "";

    [ObservableProperty]
    private string _functionBreakpointInput = "";

    [ObservableProperty]
    private string _exceptionSummary = "";

    [ObservableProperty]
    private bool _supportsDisassemble;

    [ObservableProperty]
    private bool _supportsFunctionBreakpoints;

    [ObservableProperty]
    private bool _supportsExceptionInfo;

    [ObservableProperty]
    private DapStackFrame? _selectedFrame;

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
