using System.Text;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Ide.Core.Runner;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Services;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    public event Action<string, string>? OpenProfilerReportTabRequested;
    public event Action<Core.Lsp.RefactorPlan>? OpenRefactorPreviewTabRequested;

    public Core.Lsp.RefactorTransactionHistory RefactorTransactions { get; } = new();

    public void RequestOpenRefactorPreviewTab(Core.Lsp.RefactorPlan plan) =>
        OpenRefactorPreviewTabRequested?.Invoke(plan);
    [RelayCommand]
    public async Task CloseOtherTabsAsync(DocumentTabViewModel? keepTab)
    {
        keepTab ??= ActiveTab;
        if (keepTab is null) return;
        var toClose = OpenTabs.Where(t => !ReferenceEquals(t, keepTab)).ToArray();
        foreach (var tab in toClose)
        {
            await CloseTabAsync(tab);
        }

        ActiveTab = keepTab;
    }

    [RelayCommand]
    public async Task CloseTabsToRightAsync(DocumentTabViewModel? anchorTab)
    {
        anchorTab ??= ActiveTab;
        if (anchorTab is null) return;
        var idx = OpenTabs.IndexOf(anchorTab);
        if (idx < 0 || idx >= OpenTabs.Count - 1) return;
        var toClose = OpenTabs.Skip(idx + 1).ToArray();
        foreach (var tab in toClose)
        {
            await CloseTabAsync(tab);
        }
    }

    public string? WorkspaceRootDirectory => _workspaceService.Current.RootDirectory;

    public bool IsWorkspaceRoot(string fullPath)
    {
        var root = _workspaceService.Current.RootDirectory;
        if (string.IsNullOrWhiteSpace(root)) return false;
        return string.Equals(
            Path.GetFullPath(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
    }

    public string GetRelativePath(DocumentTabViewModel tab) => GetRelativePath(tab.FilePath);

    public string GetRelativePath(string fullPath)
    {
        var root = _workspaceService.Current.RootDirectory;
        if (!string.IsNullOrWhiteSpace(root) &&
            fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetRelativePath(root, fullPath).Replace('\\', '/');
        }

        return fullPath;
    }

    [RelayCommand]
    public void RefreshFileTree() => WorkspaceExplorer.ReplaceFileTree(_workspaceService.BuildFileTree());

    public Task<string> CreateFileInWorkspaceAsync(
        string parentDirectory,
        string fileName,
        bool autoAppendOld8Extension = false,
        string? initialContent = null) =>
        _workspaceFileOperationsService.CreateFileInWorkspaceAsync(
            parentDirectory, fileName, autoAppendOld8Extension, initialContent);

    public string CreateDirectoryInWorkspace(string parentDirectory, string directoryName) =>
        _workspaceFileOperationsService.CreateDirectoryInWorkspace(parentDirectory, directoryName);

    public Task<string> RenameWorkspaceNodeAsync(string fullPath, string newName) =>
        _workspaceFileOperationsService.RenameWorkspaceNodeAsync(fullPath, newName);

    public Task DeleteWorkspaceNodeAsync(string fullPath) =>
        _workspaceFileOperationsService.DeleteWorkspaceNodeAsync(fullPath);

    public async Task RunFileAsync(string filePath)
    {
        await OpenFileAsync(filePath);
        await RunInternalAsync(
            syntaxCheckOnly: false,
            enableProfiler: false,
            entryOverride: filePath);
    }

    [RelayCommand]
    public Task BuildAsync() => _workspaceBuildService.BuildAsync();

    public Task ExportO8cAsync(string outputPath) => _workspaceBuildService.ExportO8cAsync(outputPath);

    [RelayCommand]
    public Task RunAsync()
    {
        if (SelectedRunTarget is { } target)
        {
            if (!target.IsSupported)
            {
                StatusBarMessage = target.UnsupportedReason ?? $"{target.DisplayName} 当前不可运行。";
                return Task.CompletedTask;
            }

            if (target.Kind == RunTargetKind.ProjectScript && target.ScriptEntry is { } script)
            {
                return RunProjectScriptAsync(script);
            }

            if (target.Kind == RunTargetKind.ProjectEntry)
            {
                return RunInternalAsync(syntaxCheckOnly: false, enableProfiler: false, projectEntryOnly: true);
            }
        }

        return RunInternalAsync(syntaxCheckOnly: false, enableProfiler: false);
    }

    [RelayCommand]
    public Task RunProjectEntryAsync() => RunInternalAsync(syntaxCheckOnly: false, enableProfiler: false, projectEntryOnly: true);

    [RelayCommand]
    public Task SyntaxCheckAsync() => RunInternalAsync(syntaxCheckOnly: true, enableProfiler: false);

    [RelayCommand]
    public Task ProfileAsync() => RunInternalAsync(syntaxCheckOnly: false, enableProfiler: true);

    private async Task RunInternalAsync(
        bool syntaxCheckOnly,
        bool enableProfiler,
        bool projectEntryOnly = false,
        string? entryOverride = null)
    {
        var actionLabel = syntaxCheckOnly ? "语法检查" : enableProfiler ? "性能分析" : $"运行 ({SelectedMode})";
        var sessionId = _runSession.TryBeginStart(actionLabel);
        if (sessionId is null)
        {
            // 防重复启动：启动中/运行中/停止中连点不创建第二会话
            return;
        }

        var sid = sessionId.Value;
        string? perfJsonPath = null;

        try
        {
            var (entryPath, error) = _runConfigurationService.ResolveEntryForAction(entryOverride, projectEntryOnly);
            if (entryPath is null)
            {
                StatusBarMessage = error ?? "无法确定运行入口。";
                _runSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            if (!DocumentClassifier.IsOld8Source(entryPath))
            {
                StatusBarMessage = "运行入口必须是 .old8 源码文件。";
                _runSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            if (!await _documentSaveService.SaveDirtyDocumentsBeforeActionAsync(entryPath))
            {
                _runSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            (entryPath, error) = _runConfigurationService.ResolveEntryForAction(entryOverride, projectEntryOnly);
            if (entryPath is null)
            {
                StatusBarMessage = error ?? "无法确定运行入口。";
                _runSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            _runCts?.Cancel();
            _runCts = new CancellationTokenSource();
            var ct = _runCts.Token;

            ClearOutput();
            IsBottomDebugAreaVisible = true;
            BottomTabIndex = enableProfiler ? 3 : 1;

            perfJsonPath = enableProfiler
                ? Path.Combine(Path.GetTempPath(), $"old8lang-perf-{Guid.NewGuid():N}.json")
                : null;
            string? sourceHash = enableProfiler && File.Exists(entryPath)
                ? ComputeTextHash(await File.ReadAllTextAsync(entryPath, ct))
                : null;

            var symbols = _runConfigurationService.ParsePreprocessorSymbols();
            var runCfg = _runConfigurationService.BuildCurrentRunConfig(entryPath);
            var envVars = _workspaceService.ResolveEnvironmentVariables(runCfg, _activeProjectContext);

            if (!_runSession.TryMarkRunning(sid))
            {
                // 启动阶段用户已点停止
                _runSession.CompleteExited(sid, null);
                AppendSessionOutput(sid, "\n>>> 已取消启动。\n", allowAfterStop: true);
                StatusBarMessage = "运行已停止";
                return;
            }

            AppendSessionOutput(sid, $">>> {actionLabel}: {entryPath}\n");
            StatusBarMessage = $"正在{actionLabel}...";

            RunDiagnostic? runError = null;
            var workspace = _workspaceService.Current;
            var exitCode = await _runnerService.RunFileAsync(
                entryPath,
                SelectedMode,
                symbols,
                workingDirectory: runCfg.WorkingDirectory,
                environmentVariables: envVars,
                syntaxCheckOnly: syntaxCheckOnly,
                perfOutputJsonPath: perfJsonPath,
                perfDetailed: enableProfiler && SelectedMode == ExecutionMode.Interpreter,
                onOutput: line => AppendSessionOutput(sid, line + "\n"),
                onError: line =>
                {
                    if (RunDiagnostic.Parse(line) is { } diagnostic) runError = diagnostic;
                    else AppendSessionOutput(sid, "[stderr] " + line + "\n");
                },
                cancellationToken: ct,
                environmentName: runCfg.EnvironmentName);

            if (_runSession.CompleteExited(sid, exitCode))
            {
                AppendSessionOutput(sid, $"\n>>> 进程退出，退出码：{exitCode}\n", allowAfterStop: true);
                StatusBarMessage = $"{actionLabel}完成（退出码 {exitCode}）";
                if (exitCode != 0 && !ct.IsCancellationRequested && workspace == _workspaceService.Current &&
                    runError is { } cliError && File.Exists(cliError.FilePath) &&
                    FindOpenTabByPath(cliError.FilePath)?.IsDirty != true)
                {
                    ExecutionOutput.RunDiagnostic = cliError;
                    RebuildProblemsList();
                    if (ProblemSeverityFilter is "全部" or "错误") ShowProblemsPanel();
                }

                if (exitCode != 0 && SelectedMode == ExecutionMode.Il)
                {
                    Debug.IlExceptionFrames.Clear();
                    foreach (var frame in Core.Dap.IlExceptionStackParser.Parse(OutputText))
                    {
                        Debug.IlExceptionFrames.Add(frame);
                    }
                }
            }

            if (enableProfiler && perfJsonPath is not null && File.Exists(perfJsonPath) && _runSession.IsCurrentSession(sid))
            {
                var json = await File.ReadAllTextAsync(perfJsonPath, Encoding.UTF8, ct);
                var report = ProfilerReportParser.Parse(json, entryPath, sourceHash);
                Profiler.ApplyReport(report, SelectedMode.ToString());
                OpenProfilerReportTabRequested?.Invoke(entryPath, SelectedMode.ToString());
                BottomTabIndex = 3;
            }
        }
        catch (OperationCanceledException)
        {
            if (_runSession.CompleteExited(sid, null))
            {
                AppendSessionOutput(sid, "\n>>> 已停止运行。\n", allowAfterStop: true);
                StatusBarMessage = "运行已停止";
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            if (_runSession.CompleteFailed(sid, ex.Message))
            {
                AppendSessionOutput(sid, $"\n>>> 执行失败：{ex.Message}\n", allowAfterStop: true);
                StatusBarMessage = $"执行失败：{ex.Message}";
            }
        }
        finally
        {
            // 兜底解锁，避免任何意外路径卡死按钮
            if (_runSession.IsCurrentSession(sid) && _runSession.Snapshot.IsActive)
            {
                _runSession.CompleteFailed(sid, "会话异常终止");
            }

            if (perfJsonPath is not null && File.Exists(perfJsonPath))
            {
                try { File.Delete(perfJsonPath); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
            }
        }
    }


    IReadOnlyList<DocumentTabViewModel> IWorkspaceFileOperationsHost.OpenTabs => OpenTabs;

    DocumentTabViewModel? IWorkspaceFileOperationsHost.ActiveTab
    {
        get => ActiveTab;
        set => ActiveTab = value;
    }

    IReadOnlyList<BreakpointItemViewModel> IWorkspaceFileOperationsHost.Breakpoints => Debug.Breakpoints;

    Task IWorkspaceFileOperationsHost.OpenFileAsync(string filePath) => OpenFileAsync(filePath);

    Task IWorkspaceFileOperationsHost.CloseTabAsync(DocumentTabViewModel? tab) => CloseTabAsync(tab);

    string IWorkspaceFileOperationsHost.GetRelativePath(string fullPath) => GetRelativePath(fullPath);

    string IWorkspaceFileOperationsHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    void IWorkspaceFileOperationsHost.NotifyEditorDecorationsChanged() => EditorDecorationsChanged?.Invoke();

    string IWorkspaceBuildHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    string IWorkspaceBuildHost.WorkerStatusText
    {
        get => WorkerStatusText;
        set => WorkerStatusText = value;
    }

    bool IWorkspaceBuildHost.IsBuilding
    {
        get => IsBuilding;
        set => IsBuilding = value;
    }

    int IWorkspaceBuildHost.BottomTabIndex
    {
        get => BottomTabIndex;
        set => BottomTabIndex = value;
    }

    int IWorkspaceBuildHost.RightTabIndex
    {
        get => RightTabIndex;
        set => RightTabIndex = value;
    }

    ExecutionMode IWorkspaceBuildHost.SelectedMode => SelectedMode;

    string IWorkspaceBuildHost.SelectedEnvironment => SelectedEnvironment;

    string IWorkspaceBuildHost.DefaultEnvironmentLabel => DefaultEnvironmentLabel;

    WorkspaceState IWorkspaceBuildHost.ActiveProjectContext => _activeProjectContext;

    DocumentTabViewModel? IWorkspaceBuildHost.ActiveTab => ActiveTab;

    ArtifactViewModel IWorkspaceBuildHost.Artifact => Artifact;

    void IWorkspaceBuildHost.AppendBuildLog(string line) => AppendBuildLog(line);
} 
