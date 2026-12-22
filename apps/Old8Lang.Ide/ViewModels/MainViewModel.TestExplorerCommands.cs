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
    public async Task DebugSelectedTestAsync()
    {
        if (SelectedTestCase is null)
        {
            StatusBarMessage = "请先在测试列表中选中一个用例，再启动 DAP 测试调试。";
            return;
        }

        var resolved = ResolveTestEntry();
        if (resolved is null)
        {
            StatusBarMessage = "未配置可调试的 test 脚本入口。";
            return;
        }

        var testFile = resolved.Value.FilePath;
        var row = SelectedTestCase;
        if (row.Line <= 0)
        {
            StatusBarMessage = "动态发现的用例无法在静态测试树中启动单例调试，请先静态定义该用例。";
            return;
        }

        var sessionId = _debugSession.TryBeginStart($"DAP 测试：{row.Name}");
        if (sessionId is null)
        {
            return;
        }

        var sid = sessionId.Value;
        await _debugSessionSync.ResetSessionAsync($"dap-{sid}");
        DebugSession.ActiveSessionId = sid;
        try
        {
            if (!await _documentSaveService.SaveDirtyDocumentsBeforeActionAsync(testFile))
            {
                _debugSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            var root = _activeProjectContext.RootDirectory;
            if (string.IsNullOrWhiteSpace(root))
            {
                root = Path.GetDirectoryName(testFile) ?? Directory.GetCurrentDirectory();
            }

            Debug.ClearRuntimeState();
            IsBottomDebugAreaVisible = true;
            BottomTabIndex = 4;

            var debugEnv = _workspaceService.ResolveEnvironmentVariables(_runConfigurationService.BuildCurrentRunConfig(testFile), _activeProjectContext);
            var caps = await _dapClient.ConnectStdioAsync(root, debugEnv);
            if (!_debugSession.IsCurrentSession(sid)) return;
            Debug.ApplyCapabilities(caps);
            await _debugSessionSync.SyncAllBreakpointsToDapAsync();

            var runId = $"test-debug-{DateTime.Now:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
            var eventsPath = Path.Combine(Path.GetTempPath(), $"old8lang-{runId}.jsonl");
            _pendingTestDebug = new PendingTestDebug(eventsPath, runId, row);
            await _dapClient.LaunchAsync(
                testFile,
                mode: "interpreter",
                stopOnEntry: Debug.StopOnEntry,
                noDebug: false,
                cwd: root,
                preprocessorSymbols: _runConfigurationService.ParsePreprocessorSymbols(),
                testFilter: [row.CaseId],
                testEvents: eventsPath,
                testRunId: runId);
            if (caps.SupportsConfigurationDoneRequest)
            {
                await _dapClient.ConfigurationDoneAsync();
            }

            _debugSession.TryMarkRunning(sid);
            StatusBarMessage = $"正在调试测试 ({row.Suite} > {row.Name})";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
        {
            _pendingTestDebug = null;
            _debugSession.CompleteFailed(sid, ex.Message);
            AppendOutput($"[DAP 测试] {ex.Message}\n");
        }
    }

    private void ProcessPendingTestDebug()
    {
        var pending = _pendingTestDebug;
        _pendingTestDebug = null;
        if (pending is null)
        {
            return;
        }

        var (statusText, outputLine) = TestExplorer.ProcessPendingDebug(
            pending.RunId, pending.Row, pending.EventsPath);
        TestStatusText = statusText;
        AppendOutput(outputLine);
    }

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
