using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Services;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    private void RefreshWorkspaceFromSavedConfig()
    {
        var root = _workspaceService.Current.RootDirectory;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return;

        _ = _workspaceService.OpenFolderOrProject(root);
        var documentPath = ActiveTab?.FilePath;
        var resolved = _workspaceService.ResolveDocumentContext(documentPath);

        ApplyActiveProjectContext(resolved, documentPath, restoreSelection: false);
        LoadProjectScripts(_activeProjectContext);
        UpdateStaleState();
        OnPropertyChanged(nameof(ActiveContextSummary));
        OnPropertyChanged(nameof(ToolResolutionSummary));
        OnPropertyChanged(nameof(ServiceHealthTooltip));
        EditorDecorationsChanged?.Invoke();
    }

    private ResolvedTestEntry? ResolveTestEntry() =>
        TestEntryResolver.Resolve(_activeProjectContext, ProjectScripts);

    [RelayCommand]
    public async Task RefreshTestsAsync()
    {
        var resolved = ResolveTestEntry();
        if (resolved is null)
        {
            TestExplorer.ReplaceCases([]);
            TestStatusText = _activeProjectContext.Kind == WorkspaceKind.Project
                ? "测试: 未配置指向现存 .old8 文件的 test 脚本"
                : "测试: 需要包含 o8package.json 的项目";
            return;
        }

        _testEntryFilePath = resolved.Value.FilePath;
        if (!_lspClient.IsRunning)
        {
            await _lspDocumentSession.EnsureStartedAsync(_activeProjectContext.RootDirectory);
        }

        if (!_lspClient.IsRunning)
        {
            TestStatusText = "测试: LSP 未连接，无法静态发现";
            return;
        }

        var outcome = await _testDiscoveryService.DiscoverAsync(_testEntryFilePath);
        if (outcome.Error is not null)
        {
            TestStatusText = outcome.Error;
            return;
        }

        TestExplorer.ReplaceCases(outcome.Cases);
        TestStatusText = TestCases.Count == 0
            ? "测试: 未发现 TestRunner.Describe/It 字面量用例（动态注册在运行时发现）"
            : $"测试: 发现 {TestCases.Count} 个用例";
    }

    [RelayCommand]
    public async Task RunAllTestsAsync()
    {
        if (TestCases.Count == 0)
        {
            await RefreshTestsAsync();
        }

        await _testRunCoordinator.RunAsync(filters: null);
    }

    [RelayCommand]
    public async Task RunSelectedTestAsync()
    {
        if (SelectedTestCase is null)
        {
            StatusBarMessage = "请先在测试列表中选中一个用例。";
            return;
        }

        await _testRunCoordinator.RunAsync([SelectedTestCase.CaseId]);
    }

    [RelayCommand]
    public Task DebugSelectedTestAsync() => _debugSessionLifecycleService.DebugSelectedTestAsync();

    private void ProcessPendingTestDebug() => _debugSessionLifecycleService.ProcessPendingTestDebug();

    [RelayCommand]
    public async Task RerunFailedTestsAsync()
    {
        var failed = TestExplorer.FailedTestCaseIds();
        if (failed.Count == 0)
        {
            StatusBarMessage = "没有失败或未完成的测试用例可重跑。";
            return;
        }

        await _testRunCoordinator.RunAsync(failed);
    }

    IReadOnlyList<DocumentTabViewModel> ITestRunHost.OpenTabs => OpenTabs;

    WorkspaceState ITestRunHost.ActiveProjectContext => _activeProjectContext;

    Task<bool>? ITestRunHost.ConfirmSaveAndRun(string label) => ConfirmSaveAndRunAsync?.Invoke(label);

    Task ITestRunHost.SaveTabAsync(DocumentTabViewModel tab) => _documentSaveService.SaveTabAsync(tab);

    CancellationTokenSource? ITestRunHost.RunCts
    {
        get => _runCts;
        set => _runCts = value;
    }

    void ITestRunHost.ClearOutput() => ClearOutput();

    void ITestRunHost.ShowTestsBottomPanel()
    {
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 4;
    }

    void ITestRunHost.AppendSessionOutput(long sessionId, string text, bool allowAfterStop) =>
        AppendSessionOutput(sessionId, text, allowAfterStop);

    RunConfiguration ITestRunHost.BuildCurrentRunConfig(string? entryOverride) => _runConfigurationService.BuildCurrentRunConfig(entryOverride);

    ResolvedTestEntry? ITestRunHost.ResolveTestEntry() => ResolveTestEntry();

    string? ITestRunHost.TestEntryFilePath
    {
        get => _testEntryFilePath;
        set => _testEntryFilePath = value;
    }

    bool ITestRunHost.IsProjectScriptRunning
    {
        get => IsProjectScriptRunning;
        set => IsProjectScriptRunning = value;
    }

    ProjectScriptEntry? ITestRunHost.ActiveProjectScript
    {
        get => ActiveProjectScript;
        set => ActiveProjectScript = value;
    }

    string ITestRunHost.TestStatusText
    {
        get => TestStatusText;
        set => TestStatusText = value;
    }

    string ITestRunHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }
}
