using Old8Lang.Ide.Models;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Services;

using System.Collections.ObjectModel;

using Old8Lang.Ide.Core.Workspace;

using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

/// <summary>Partial implementation split from MainViewModel.RiderExperience.</summary>
public sealed partial class MainViewModel
{

    [RelayCommand]
    public Task GoToLastEditAsync() => _navigationHistoryService.GoToLastEditAsync();

    [RelayCommand]
    public Task OpenRecentLocationsAsync() => _navigationHistoryService.OpenRecentLocationsAsync();

    public void ClearNavigationHistory() => _navigationHistoryService.ClearNavigationHistory();

    public void RecordNavigationVisit(string filePath, int line, int column, NavigationSelection? selection = null) =>
        _navigationHistoryService.RecordNavigationVisit(filePath, line, column, selection);

    public void RecordNavigationEdit(string filePath, int line, int column, NavigationSelection? selection = null) =>
        _navigationHistoryService.RecordNavigationEdit(filePath, line, column, selection);

    public Task NavigateToHistoryLocationAsync(NavigationLocation location, bool recordVisit = true) =>
        _navigationHistoryService.NavigateToHistoryLocationAsync(location, recordVisit);

    [RelayCommand]
    public Task NavigateBackAsync() => _navigationHistoryService.NavigateBackAsync();

    [RelayCommand]
    public Task NavigateForwardAsync() => _navigationHistoryService.NavigateForwardAsync();

    // ==================== G1/G2 项目配置推送与项目检查 ====================

    public long ConfigRevision => _projectInspectionService.ConfigRevision;

    public IReadOnlyList<string> CollectConfiguredProjectRoots() =>
        _projectInspectionService.CollectConfiguredProjectRoots();

    public object BuildProjectConfigurationPayload(IReadOnlyList<string> roots) =>
        _projectInspectionService.BuildProjectConfigurationPayload(roots);

    public Task PushProjectConfigurationAsync() => _projectInspectionService.PushProjectConfigurationAsync();

    [RelayCommand]
    public Task InspectCurrentProjectAsync() => _projectInspectionService.InspectCurrentProjectAsync();

    public Task InspectProjectAsync() => InspectCurrentProjectAsync();

    [RelayCommand]
    public void CancelProjectInspection() => _projectInspectionService.CancelProjectInspection();

    public IReadOnlyList<(string FilePath, string Reason)> GetUninspectedProjectFiles(string? root = null) =>
        _projectInspectionService.GetUninspectedProjectFiles(root);

    partial void OnProblemSourceFilterChanged(string value)
    {
        _ = value;
        RebuildProblemsList();
    }
    partial void OnProblemProjectFilterChanged(string value)
    {
        _ = value;
        RebuildProblemsList();
    }

    internal void OnProjectRootOrModeInvalidated() => _projectInspectionService.OnProjectRootOrModeInvalidated();

    internal Task RefreshProjectInspectionAfterBufferClosedAsync(DocumentTabViewModel tab) =>
        _projectInspectionService.RefreshProjectInspectionAfterBufferClosedAsync(tab);

    // ==================== H1 行内测试入口 ====================

    public IReadOnlyList<TestCaseRowViewModel> GetTestsForFileLine(string? filePath, int line)
    {
        if (string.IsNullOrWhiteSpace(filePath) || line <= 0) return [];
        return [.. TestCases
            .Where(row => row.Line == line &&
                          string.Equals(Path.GetFullPath(row.FilePath), Path.GetFullPath(filePath), StringComparison.OrdinalIgnoreCase))];
    }

    public async Task RunTestCaseAsync(TestCaseRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        SelectedTestCase = row;
        await RunSelectedTestAsync();
    }

    public async Task DebugTestCaseAsync(TestCaseRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        SelectedTestCase = row;
        await DebugSelectedTestAsync();
    }

    public async Task JumpToTestCaseAsync(TestCaseRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Line <= 0) return;
        await JumpToSourceAsync(row.FilePath, row.Line, row.Column + 1);
    }

    // ==================== E2 调用层次与类型层次 ====================

    public Task ShowCallHierarchyAsync() => _lspHierarchySessionService.ShowCallHierarchyAsync();

    public Task ShowTypeHierarchyAsync() => _lspHierarchySessionService.ShowTypeHierarchyAsync();

    public Task ExpandHierarchyNodeAsync(HierarchyNodeViewModel node) =>
        _lspHierarchySessionService.ExpandHierarchyNodeAsync(node);

    public Task JumpToHierarchyNodeAsync(HierarchyNodeViewModel node) =>
        _lspHierarchySessionService.JumpToHierarchyNodeAsync(node);

    public Task<LspChangeSignatureImpactResult?> RequestChangeSignatureImpactAsync(
        int line,
        int character,
        string? parameterName = null,
        string? newName = null,
        CancellationToken cancellationToken = default,
        string? filePath = null) =>
        CreateChangeSignatureImpactService().RequestImpactAsync(
            line, character, parameterName, newName, cancellationToken, filePath);

    public Task<bool> ApplyChangeSignatureImpactAsync(LspChangeSignatureImpactResult? result) =>
        CreateChangeSignatureImpactService().ApplyImpactAsync(result);

    private ChangeSignatureImpactService CreateChangeSignatureImpactService() =>
        new(_lspFeatureGateway, this);

    WorkspaceState IProjectInspectionHost.ActiveProjectContext => _activeProjectContext;

    IReadOnlyList<DocumentTabViewModel> IProjectInspectionHost.OpenTabs => OpenTabs;

    IdeSettings IProjectInspectionHost.CurrentSettings => CurrentSettings;

    ExecutionMode IProjectInspectionHost.SelectedMode => SelectedMode;

    ObservableCollection<string> IProjectInspectionHost.ProblemProjectFilterOptions => LspNavigation.ProblemProjectFilterOptions;

    string IProjectInspectionHost.ProblemProjectFilter
    {
        get => ProblemProjectFilter;
        set => ProblemProjectFilter = value;
    }

    string IProjectInspectionHost.ProjectInspectionStatusText
    {
        get => ProjectInspectionStatusText;
        set => ProjectInspectionStatusText = value;
    }

    string IProjectInspectionHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    void IProjectInspectionHost.AppendBuildLog(string line) => AppendBuildLog(line);

    void IProjectInspectionHost.RebuildProblemsList() => RebuildProblemsList();

    NavigationHistory INavigationHistoryHost.Navigation => LspNavigation.Navigation;

    string INavigationHistoryHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    string INavigationHistoryHost.NavigationStatusText
    {
        get => NavigationStatusText;
        set => NavigationStatusText = value;
    }

    Func<IReadOnlyList<NavigationLocation>, Task<NavigationLocation?>>? INavigationHistoryHost.ChooseNavigationLocation =>
        ChooseNavigationLocationAsync;

    Task INavigationHistoryHost.OpenFileAsync(string filePath) => OpenFileAsync(filePath);

    DocumentTabViewModel? INavigationHistoryHost.FindOpenTabByPath(string filePath) => FindOpenTabByPath(filePath);

    void INavigationHistoryHost.NavigateToLocation(string filePath, int line, int column) =>
        NavigateToLocationRequested?.Invoke(filePath, line, column);

    void INavigationHistoryHost.RestoreNavigationSelection(NavigationLocation location) =>
        NavigationRestoreRequested?.Invoke(location);

    void INavigationHistoryHost.NotifyNavigationHistoryChanged()
    {
        OnPropertyChanged(nameof(HasNavigationBack));
        OnPropertyChanged(nameof(HasNavigationForward));
        OnPropertyChanged(nameof(HasLastEdit));
    }

    DocumentTabViewModel? ILspHierarchySessionHost.ActiveTab => ActiveTab;

    string ILspHierarchySessionHost.HierarchyTitle
    {
        get => HierarchyTitle;
        set => HierarchyTitle = value;
    }

    string ILspHierarchySessionHost.HierarchyStatusText
    {
        get => HierarchyStatusText;
        set => HierarchyStatusText = value;
    }

    ObservableCollection<HierarchyNodeViewModel> ILspHierarchySessionHost.HierarchyRoots =>
        HierarchyRoots;

    string ILspHierarchySessionHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    int ILspHierarchySessionHost.BottomTabIndex
    {
        get => BottomTabIndex;
        set => BottomTabIndex = value;
    }

    Task ILspHierarchySessionHost.JumpToSourceAsync(string filePath, int line, int column) =>
        JumpToSourceAsync(filePath, line, column);

    (LspRequestTicket Ticket, CancellationToken Token) ILspHierarchySessionHost.BeginLspRequest(
        string feature, string filePath, int documentVersion) =>
        BeginLspRequest(feature, filePath, documentVersion);

    bool ILspHierarchySessionHost.IsLspRequestCurrent(LspRequestTicket ticket, string filePath, int currentDocumentVersion) =>
        IsLspRequestCurrent(ticket, filePath, currentDocumentVersion);

    void ILspHierarchySessionHost.CompleteLspRequest(LspRequestTicket ticket) => CompleteLspRequest(ticket);

    DocumentTabViewModel? IChangeSignatureImpactHost.ActiveTab => ActiveTab;

    DocumentTabViewModel? IChangeSignatureImpactHost.FindOpenTabByPath(string path) => FindOpenTabByPath(path);

    bool IChangeSignatureImpactHost.IsLspRequestAvailable => IsLspRequestAvailable;

    string IChangeSignatureImpactHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    Task<bool> IChangeSignatureImpactHost.ApplyWorkspaceEditSafelyAsync(LspWorkspaceEdit edit) =>
        ApplyWorkspaceEditSafelyAsync(edit);
}
