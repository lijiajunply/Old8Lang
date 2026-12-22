using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.Services;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    private readonly DebugSessionLifecycleService _debugSessionLifecycleService;

    [RelayCommand]
    public void StopRun()
    {
        var stoppedSession = _runSession.TryRequestStop();
        if (stoppedSession is null)
        {
            return;
        }

        _runCts?.Cancel();
        _runnerService.Stop();
        StatusBarMessage = "正在停止进程...";
    }

    [RelayCommand]
    public async Task SendStdinAsync()
    {
        if (string.IsNullOrEmpty(StdinText)) return;
        var text = StdinText;
        StdinText = "";
        AppendOutput($"> {text}\n");
        await _runnerService.WriteStandardInputAsync(text);
    }

    // ==================== 调试命令 (D01-D08) ====================

    [RelayCommand]
    public Task StartDebugAsync() => _debugSessionLifecycleService.StartDebugCoreAsync(entryOverride: null);

    public async Task DebugFileAsync(string filePath)
    {
        await OpenFileAsync(filePath);
        await _debugSessionLifecycleService.StartDebugCoreAsync(entryOverride: filePath);
    }

    [RelayCommand]
    public Task AttachRemoteDebugAsync() => _debugSessionLifecycleService.AttachRemoteDebugAsync();

    [RelayCommand]
    public Task DebugContinueAsync() => _debugSessionLifecycleService.ContinueAsync();

    [RelayCommand]
    public Task DebugPauseAsync() => _debugSessionLifecycleService.PauseAsync();

    [RelayCommand]
    public Task DebugStepOverAsync() => _debugSessionLifecycleService.StepOverAsync();

    [RelayCommand]
    public Task DebugStepInAsync() => _debugSessionLifecycleService.StepInAsync();

    [RelayCommand]
    public Task DebugStepOutAsync() => _debugSessionLifecycleService.StepOutAsync();

    [RelayCommand]
    public Task StopDebugAsync() => _debugSessionLifecycleService.StopDebugAsync();

    [RelayCommand]
    public Task EvaluateWatchAsync() => _debugSessionLifecycleService.EvaluateWatchAsync();

    public Task RefreshAllWatchesAsync() => _debugSessionLifecycleService.RefreshAllWatchesAsync();

    public Task EvaluateDebugReplAsync() => _debugSessionLifecycleService.EvaluateDebugReplAsync();

    public Task<DapEvaluateResult?> EvaluateDataTipAsync(string expression) =>
        _debugSessionLifecycleService.EvaluateDataTipAsync(expression);

    public Task RunToCursorAsync(string filePath, int line) =>
        _debugSessionLifecycleService.RunToCursorAsync(filePath, line);

    public Task DebugIlExceptionWithVmAsync(IlExceptionFrame frame) =>
        _debugSessionLifecycleService.DebugIlExceptionWithVmAsync(frame);

    public Task ToggleBreakpointAsync(string filePath, int line) =>
        _breakpointEditService.ToggleBreakpointAsync(filePath, line);

    public Task SetBreakpointEnabledAsync(string filePath, int line, bool enabled) =>
        _breakpointEditService.SetBreakpointEnabledAsync(filePath, line, enabled);

    public Task RemoveBreakpointAsync(string filePath, int line) =>
        _breakpointEditService.RemoveBreakpointAsync(filePath, line);

    public Task SetAllBreakpointsEnabledAsync(bool enabled) =>
        _breakpointEditService.SetAllBreakpointsEnabledAsync(enabled);

    public Task RemoveAllBreakpointsAsync() => _breakpointEditService.RemoveAllBreakpointsAsync();

    public async Task JumpToBreakpointAsync(BreakpointItemViewModel breakpoint)
    {
        if (!File.Exists(breakpoint.FilePath))
        {
            StatusBarMessage = $"无法定位断点：文件不存在（{Path.GetFileName(breakpoint.FilePath)}）";
            return;
        }

        await JumpToSourceAsync(breakpoint.FilePath, breakpoint.Line);
    }

    public DapCapabilities? DebugCapabilities => _dapClient.Capabilities;

    public Task<bool> ApplyBreakpointAdvancedEditAsync(
        BreakpointItemViewModel breakpoint,
        BreakpointAdvancedEdit edit) =>
        _breakpointEditService.ApplyBreakpointAdvancedEditAsync(breakpoint, edit);

    public Task SelectDebugFrameAsync(DapStackFrame frame) =>
        _debugSessionLifecycleService.SelectDebugFrameAsync(frame);

    string IBreakpointEditHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    void IBreakpointEditHost.NotifyEditorDecorationsChanged() => EditorDecorationsChanged?.Invoke();

    internal static (List<BreakpointItemViewModel> Supported, List<DapSourceBreakpoint> Requested) PlanBreakpointSync(
        IEnumerable<BreakpointItemViewModel> all,
        DapCapabilities? capabilities,
        IReadOnlySet<int> conflictingLines) =>
        BreakpointSyncPlanner.Plan(all, capabilities, conflictingLines);

    internal static void ApplyBreakpointSyncResults(
        IReadOnlyList<BreakpointItemViewModel> supported,
        IReadOnlyList<DapBreakpointResult> results,
        IReadOnlySet<int> conflictingLines) =>
        BreakpointSyncPlanner.ApplyResults(supported, results, conflictingLines);

    /// <summary>
    /// 窗口失焦或应用退到后台时，统一把各处已揭示的敏感值重新遮罩。
    /// </summary>
    public void MaskSensitiveForms() => _documentSaveService.MaskSensitiveForms();

    WorkspaceState IRunConfigurationHost.ActiveProjectContext => _activeProjectContext;

    string? IRunConfigurationHost.ActiveDocumentFilePath => ActiveTab?.FilePath;

    ExecutionMode IRunConfigurationHost.SelectedMode => SelectedMode;

    string IRunConfigurationHost.SelectedEnvironment => SelectedEnvironment;

    string IRunConfigurationHost.DefaultEnvironmentLabel => DefaultEnvironmentLabel;

    string IRunConfigurationHost.PreprocessorSymbolsText => PreprocessorSymbolsText;

    ExecutionMode IDebugSessionLifecycleHost.SelectedMode => SelectedMode;
    Func<Task<string?>>? IDebugSessionLifecycleHost.ChooseDebugBackendForIlAsync => ChooseDebugBackendForIlAsync;
    WorkspaceState IDebugSessionLifecycleHost.ActiveProjectContext => _activeProjectContext;
    IList<DocumentTabViewModel> IDebugSessionLifecycleHost.OpenTabs => OpenTabs;
    DocumentTabViewModel? IDebugSessionLifecycleHost.ActiveTab
    {
        get => ActiveTab;
        set => ActiveTab = value;
    }
    TestCaseRowViewModel? IDebugSessionLifecycleHost.SelectedTestCase => SelectedTestCase;
    bool IDebugSessionLifecycleHost.IsBottomDebugAreaVisible
    {
        get => IsBottomDebugAreaVisible;
        set => IsBottomDebugAreaVisible = value;
    }
    int IDebugSessionLifecycleHost.BottomTabIndex
    {
        get => BottomTabIndex;
        set => BottomTabIndex = value;
    }
    string IDebugSessionLifecycleHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }
    string IDebugSessionLifecycleHost.TestStatusText
    {
        get => TestStatusText;
        set => TestStatusText = value;
    }
    Task IDebugSessionLifecycleHost.OpenFileAsync(string filePath) => OpenFileAsync(filePath);
    ResolvedTestEntry? IDebugSessionLifecycleHost.ResolveTestEntry() => ResolveTestEntry();
    void IDebugSessionLifecycleHost.AppendOutput(string text) => AppendOutput(text);
    void IDebugSessionLifecycleHost.AppendBuildLog(string text) => AppendBuildLog(text);
    void IDebugSessionLifecycleHost.ResetBreakpointVerification() => ResetBreakpointVerification();
    void IDebugSessionLifecycleHost.NotifyEditorDecorationsChanged() => EditorDecorationsChanged?.Invoke();
    void IDebugSessionLifecycleHost.RequestNavigateToLocation(string filePath, int line, int column) =>
        NavigateToLocationRequested?.Invoke(filePath, line, column);
}
