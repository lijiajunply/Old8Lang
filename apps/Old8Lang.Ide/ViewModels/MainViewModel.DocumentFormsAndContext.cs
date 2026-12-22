using System.Collections.ObjectModel;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Services;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    private readonly SourceNavigationService _sourceNavigationService;
    private readonly DocumentFormsService _documentFormsService;
    private readonly SessionPersistenceService _sessionPersistenceService;
    public Task JumpToSourceAsync(string? filePath, int line, int column = 1) =>
        _sourceNavigationService.JumpToSourceAsync(filePath, line, column);

    /// <summary>
    /// 按问题面板顺序定位下一条/上一条可定位诊断（F8 / Shift+F8），首末处回绕并给出边界提示。
    /// </summary>
    public Task NavigateProblemAsync(bool next) => _sourceNavigationService.NavigateProblemAsync(next);

    public Task JumpToProfiledFunctionAsync(FunctionBarItem item) =>
        _sourceNavigationService.JumpToProfiledFunctionAsync(item);

    public void SaveSession() => _sessionPersistenceService.SaveSession();

    // ==================== 表单 / 项目脚本 / 本地诊断 ====================

    private void EnsureFormModels(DocumentTabViewModel tab) => _documentFormsService.EnsureFormModels(tab);

    private void RefreshFormAfterTextChange(DocumentTabViewModel tab) =>
        _documentFormsService.RefreshFormAfterTextChange(tab);

    private void RefreshLocalDocumentState(DocumentTabViewModel tab) =>
        _documentFormsService.RefreshLocalDocumentState(tab);

    private void ScheduleLocalDocumentRefresh(DocumentTabViewModel tab) =>
        _documentFormsService.ScheduleLocalDocumentRefresh(tab);

    private void AttachTabBehaviors(DocumentTabViewModel tab) => _documentFormsService.AttachTabBehaviors(tab);

    private void LoadProjectScripts(WorkspaceState state)
    {
        var result = WorkspaceExplorer.LoadProjectScripts(state, _lastScriptName);
        _lastScriptName = result.LastScriptName;
        HasLastScript = result.HasLastScript;
        if (result.ActiveScript is not null)
        {
            ActiveProjectScript = result.ActiveScript;
        }
        else if (result.Status is not null)
        {
            ProjectScriptStatus = result.Status;
        }

        if (result.RefreshRunTargets)
        {
            RefreshRunTargets();
        }

        if (result.RefreshTests && _lspClient.IsRunning)
        {
            _ = RefreshTestsAsync();
        }
    }

    public void RefreshRunTargets()
    {
        SelectedRunTarget = WorkspaceExplorer.RefreshRunTargets(
            _activeProjectContext, ActiveTab, SelectedRunTarget?.Id);
    }

    private string? GetContextKey(WorkspaceState state)
    {
        if (state.Kind == WorkspaceKind.SingleFile) return null;
        return state.ConfigFilePath ?? state.RootDirectory;
    }

    private void RememberCurrentSelection()
    {
        if (string.IsNullOrWhiteSpace(_activeContextKey)) return;
        _projectSelections[_activeContextKey] = new ProjectContextSelection(
            SelectedMode,
            SelectedEnvironment,
            SelectedRunTarget?.Id);
    }

    private void UpdateActiveEnvironmentList(WorkspaceState context)
    {
        var environments = context.AvailableEnvironments;
        WorkspaceExplorer.ReplaceEnvironments(environments);
        if (SelectedEnvironment != DefaultEnvironmentLabel &&
            !environments.Contains(SelectedEnvironment, StringComparer.Ordinal))
        {
            _isSwitchingProjectContext = true;
            SelectedEnvironment = DefaultEnvironmentLabel;
            _isSwitchingProjectContext = false;
        }
    }

    private void ApplyActiveProjectContext(WorkspaceState context, string? documentPath, bool restoreSelection)
    {
        _ = documentPath;
        _interpreterSessionService.CloseIfRootChanged(
            context.RootDirectory,
            "项目已切换，旧解释会话已关闭；下次发送将重新打开。");

        _activeProjectContext = context;
        var nextKey = GetContextKey(context);
        _activeContextKey = nextKey;

        UpdateActiveEnvironmentList(context);
        if (context.Kind == WorkspaceKind.Project)
        {
            var projectName = context.ProjectConfig?.ProjectName ?? Path.GetFileName(context.RootDirectory);
            WorkspaceTitle = context.ConfigError is null
                ? $"项目：{projectName} ({context.RootDirectory})"
                : $"项目配置错误：{context.ConfigError}";
        }
        else if (context.Kind == WorkspaceKind.Folder)
        {
            WorkspaceTitle = $"文件夹：{context.RootDirectory}";
        }

        if (restoreSelection && nextKey is not null && _projectSelections.TryGetValue(nextKey, out var selection))
        {
            _isSwitchingProjectContext = true;
            if (AvailableEnvironments.Contains(selection.Environment))
            {
                SelectedEnvironment = selection.Environment;
            }

            SelectedMode = selection.Mode;
            _isSwitchingProjectContext = false;
            if (!string.IsNullOrWhiteSpace(selection.TargetId))
            {
                var target = RunTargets.FirstOrDefault(t => t.Id == selection.TargetId);
                if (target is not null) SelectedRunTarget = target;
            }
        }
        else if (!restoreSelection && context.Kind == WorkspaceKind.Project && context.ProjectConfig is not null)
        {
            _isSwitchingProjectContext = true;
            SelectedMode = WorkspaceService.ParseRuntimeName(context.ProjectConfig.Old8Lang.Runtime);
            _isSwitchingProjectContext = false;
        }

        OnPropertyChanged(nameof(ActiveProjectContext));
        OnPropertyChanged(nameof(ActiveContextSummary));
        OnPropertyChanged(nameof(ToolResolutionSummary));
        OnPropertyChanged(nameof(ServiceHealthTooltip));
    }

    private void UpdateActiveProjectContext(string? documentPath)
    {
        var workspace = _workspaceService.Current;
        if (string.IsNullOrWhiteSpace(workspace.RootDirectory))
        {
            return;
        }

        var resolved = _workspaceService.ResolveDocumentContext(documentPath);
        var nextKey = GetContextKey(resolved);
        if (string.Equals(nextKey, _activeContextKey, StringComparison.Ordinal) &&
            resolved.Kind == _activeProjectContext.Kind &&
            resolved.ConfigError == _activeProjectContext.ConfigError &&
            resolved.RootDirectory == _activeProjectContext.RootDirectory)
        {
            return;
        }

        RememberCurrentSelection();
        ApplyActiveProjectContext(resolved, documentPath, restoreSelection: true);
        LoadProjectScripts(resolved);
        RefreshRunTargets();
        UpdateStaleState();
    }


    void ISourceNavigationHost.NavigateToLocation(string filePath, int line, int column) =>
        NavigateToLocationRequested?.Invoke(filePath, line, column);

    Task IDocumentFormsServiceHost.RunProjectScriptAsync(ProjectScriptEntry entry) => RunProjectScriptAsync(entry);

    Task IDocumentFormsServiceHost.OpenFileAsync(string filePath) => OpenFileAsync(filePath);

    void IDocumentFormsServiceHost.NavigateToLocation(string filePath, int line, int column) =>
        NavigateToLocationRequested?.Invoke(filePath, line, column);

    void IDocumentFormsServiceHost.RebuildProblemsList() => RebuildProblemsList();

    void IDocumentFormsServiceHost.NotifyEditorDecorationsChanged() => EditorDecorationsChanged?.Invoke();

    ObservableCollection<DocumentTabViewModel> ISessionPersistenceHost.OpenTabs => OpenTabs;

    DocumentTabViewModel? ISessionPersistenceHost.ActiveTab => ActiveTab;

    IReadOnlyList<string> ISessionPersistenceHost.RecentFiles => RecentFiles;

    ExecutionMode ISessionPersistenceHost.SelectedMode => SelectedMode;

    string ISessionPersistenceHost.SelectedEnvironment => SelectedEnvironment;

    string ISessionPersistenceHost.DefaultEnvironmentLabel => DefaultEnvironmentLabel;

    IReadOnlyList<BreakpointItemViewModel> ISessionPersistenceHost.Breakpoints => Debug.Breakpoints;

    string? ISessionPersistenceHost.LastScriptName => _lastScriptName;

    IdeUiPreferences ISessionPersistenceHost.BuildUiPreferences() => BuildUiPreferences();
} 
