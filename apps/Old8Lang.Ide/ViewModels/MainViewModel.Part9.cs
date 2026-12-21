using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Ide.Core.Runner;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Worker;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Services;
using Old8Lang.Ide.Core.Sessions;
using Old8Lang.Ide.Core.Testing;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    public async Task JumpToSourceAsync(string? filePath, int line, int column = 1)
    {
        if (line <= 0) return;
        if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
        {
            await OpenFileAsync(filePath);
            if (!_suppressNavigationRecording)
            {
                RecordNavigationVisit(filePath, line, Math.Max(1, column));
            }
            NavigateToLocationRequested?.Invoke(filePath, line, Math.Max(1, column));
        }
        else if (ActiveTab is not null)
        {
            if (!_suppressNavigationRecording)
            {
                RecordNavigationVisit(ActiveTab.FilePath, line, Math.Max(1, column));
            }
            NavigateToLocationRequested?.Invoke(ActiveTab.FilePath, line, Math.Max(1, column));
        }
    }

    /// <summary>
    /// 按问题面板顺序定位下一条/上一条可定位诊断（F8 / Shift+F8），首末处回绕并给出边界提示。
    /// </summary>
    public async Task NavigateProblemAsync(bool next)
    {
        var locatable = Problems
            .Where(p => !string.IsNullOrWhiteSpace(p.FilePath) && p.Line > 0)
            .Select(p => new DiagnosticLocation(p.FilePath, p.Line, p.Column, p.FileName, p.Message, p.Severity))
            .ToArray();
        var currentIndex = locatable.Length == 0
            ? -1
            : Math.Clamp(_diagnosticNavIndex, -1, locatable.Length - 1);
        var result = next
            ? DiagnosticNavigation.Next(locatable, currentIndex)
            : DiagnosticNavigation.Previous(locatable, currentIndex);
        _diagnosticNavIndex = result.Index;
        if (result.Target is { } target)
        {
            await JumpToSourceAsync(target.FilePath, target.Line, Math.Max(1, target.Column));
        }

        StatusBarMessage = result.Message;
    }

    public async Task JumpToProfiledFunctionAsync(FunctionBarItem item)
    {
        var report = Profiler.CurrentReport;
        if (report?.SourceFilePath is null || !File.Exists(report.SourceFilePath)) return;
        await OpenFileAsync(report.SourceFilePath);
        if (ActiveTab is null) return;

        var line = ProfilerReportParser.FindFunctionLine(ActiveTab.Document.Text, item.FunctionName);
        if (line is null)
        {
            StatusBarMessage = $"无法定位函数 {item.FunctionName}（可能是匿名函数或源码已变更）";
            return;
        }

        NavigateToLocationRequested?.Invoke(ActiveTab.FilePath, line.Value, 1);
    }

    public void SaveSession()
    {
        try
        {
            var state = new IdeSessionState
            {
                WorkspaceRoot = _workspaceService.Current.RootDirectory,
                OpenFiles = OpenTabs.Where(t => !t.IsReadOnly).Select(t => t.FilePath).ToList(),
                ActiveFile = ActiveTab is { IsReadOnly: false } ? ActiveTab.FilePath : null,
                RecentFiles = _recentFiles.Take(20).ToList(),
                SelectedMode = SelectedMode,
                SelectedEnvironment = SelectedEnvironment == DefaultEnvironmentLabel ? null : SelectedEnvironment,
                PreprocessorSymbols = ParsePreprocessorSymbols().ToList(),
                LastScriptName = _lastScriptName,
                Breakpoints = Debug.Breakpoints.Select(b => new PersistedBreakpoint(
                    b.FilePath, b.Line, b.Enabled, b.Condition, b.HitCondition, b.LogMessage)).ToList()
            };
            BuildUiPreferences().ApplyToSession(state);
            _workspaceService.SaveSessionState(state, _workspaceService.Current.RootDirectory, mirrorToAppData: true);
        }
        catch (Exception __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }
    }

    // ==================== 表单 / 项目脚本 / 本地诊断 ====================

    private void EnsureFormModels(DocumentTabViewModel tab)
    {
        if (!tab.IsFormAvailable) return;

        if (tab.IsProjectConfig)
        {
            if (tab.ProjectForm is null)
            {
                tab.ProjectForm = new ProjectFormViewModel(tab);
                tab.ProjectForm.RunScriptRequested += entry => _ = RunProjectScriptAsync(entry);
                tab.ProjectForm.OpenFileRequested += path => _ = OpenFileAsync(path);
            }

            if (!tab.ProjectForm.IsApplyingEdit)
            {
                tab.ProjectForm.ReloadFromText();
            }

            return;
        }

        if (tab.IsEnvFile && tab.EnvForm is null)
        {
            tab.EnvForm = new EnvFormViewModel(tab, _workspaceService.Current.RootDirectory);
            tab.EnvForm.LocateLineRequested += line =>
                NavigateToLocationRequested?.Invoke(tab.FilePath, line, 1);
        }
    }

    private void RefreshFormAfterTextChange(DocumentTabViewModel tab)
    {
        if (tab.ProjectForm is { IsApplyingEdit: false } projectForm)
        {
            projectForm.ReloadFromText();
        }

        if (tab.EnvForm is { IsApplyingEdit: false } envForm)
        {
            envForm.ReloadFromText();
        }
    }

    private void RefreshLocalDocumentState(DocumentTabViewModel tab)
    {
        if (!tab.IsStructuredDocument) return;

        if (tab.IsJson)
        {
            tab.ApplyLocalDiagnostics(JsonDiagnosticsAnalyzer.Analyze(tab.Document.Text, tab.IsProjectConfig));
        }
        else if (tab.IsEnvFile)
        {
            var isOld8Env = DocumentClassifier.IsOld8EnvFileName(Path.GetFileName(tab.FilePath));
            var document = EnvDocument.Parse(tab.Document.Text, isOld8Env);
            tab.ApplyLocalDiagnostics(document.Diagnostics.Select(ToLspDiagnostic));
        }

        RebuildProblemsList();
        EditorDecorationsChanged?.Invoke();
    }

    private static LspDiagnostic ToLspDiagnostic(EnvDiagnostic diagnostic)
    {
        var line = Math.Max(0, diagnostic.LineNumber - 1);
        var start = Math.Max(0, diagnostic.StartColumn);
        var length = Math.Max(1, diagnostic.Length);
        return new LspDiagnostic(
            new LspRange(new LspPosition(line, start), new LspPosition(line, start + length)),
            diagnostic.Severity,
            diagnostic.Message,
            "env-local");
    }

    private void ScheduleLocalDocumentRefresh(DocumentTabViewModel tab)
    {
        _localDocDebounceCts?.Cancel();
        _localDocDebounceCts = new CancellationTokenSource();
        var ct = _localDocDebounceCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(200, ct);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    RefreshLocalDocumentState(tab);
                    RefreshFormAfterTextChange(tab);
                });
            }
            catch (OperationCanceledException __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }
        }, ct);
    }

    private void AttachTabBehaviors(DocumentTabViewModel tab)
    {
        tab.Document.Changed += (_, e) =>
        {
            if (tab.IsOld8File)
            {
                TrackBreakpointsAfterChange(tab, e);
            }

            EditorDecorationsChanged?.Invoke();
        };
    }

    private void TrackBreakpointsAfterChange(DocumentTabViewModel tab, DocumentChangeEventArgs e)
    {
        if (e.RemovalLength == 0 && e.InsertionLength == 0) return;

        var breakpoints = Debug.Breakpoints
            .Where(b => string.Equals(b.FilePath, tab.FilePath, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (breakpoints.Count == 0) return;

        var document = tab.Document;
        var firstChangedLine = document.GetLineByOffset(Math.Clamp(e.Offset, 0, document.TextLength)).LineNumber;
        var insertionEndLine = document.GetLineByOffset(
            Math.Clamp(e.Offset + e.InsertionLength, 0, document.TextLength)).LineNumber;
        var insertedLineCount = CountNewLines(e.InsertedText?.Text);
        var removedLineCount = CountNewLines(e.RemovedText?.Text);
        // 删除跨越多行时，改动区间必须覆盖被删掉的旧行，否则断点会被误判为“在改动之后”。
        var changedEndLine = BreakpointLineTracker.ComputeChangedEndLine(
            firstChangedLine, insertionEndLine, removedLineCount);
        var lineStart = document.GetLineByOffset(Math.Clamp(e.Offset, 0, document.TextLength));
        var insertionAtLineStart = e.Offset == lineStart.Offset;

        foreach (var breakpoint in breakpoints)
        {
            breakpoint.Line = Math.Clamp(
                BreakpointLineTracker.Adjust(
                    breakpoint.Line,
                    firstChangedLine,
                    changedEndLine,
                    insertedLineCount,
                    removedLineCount,
                    insertionAtLineStart),
                1,
                document.LineCount);
            breakpoint.State = BreakpointState.Pending;
            breakpoint.ActualLine = null;
            breakpoint.StatusMessage = null;
        }

        foreach (var group in breakpoints.GroupBy(b => b.Line).Where(group => group.Count() > 1))
            foreach (var breakpoint in group)
                breakpoint.StatusMessage = "多个断点已移动到同一行，请检查各自配置";

        if (_dapClient.IsConnected)
        {
            _ = SyncBreakpointsAfterEditAsync(tab.FilePath);
        }
    }

    private async Task SyncBreakpointsAfterEditAsync(string filePath)
    {
        try
        {
            await SyncFileBreakpointsToDapAsync(filePath);
        }
        catch (Exception ex)
        {
            AppendBuildLog($"[DAP] 断点同步失败：{ex.Message}");
        }
    }

    private static int CountNewLines(string? text)
        => string.IsNullOrEmpty(text) ? 0 : text.Count(c => c == '\n');

    private void LoadProjectScripts(WorkspaceState state)
    {
        ProjectScripts.Clear();
        if (state is not { Kind: WorkspaceKind.Project, ConfigFilePath: { } configPath } || !File.Exists(configPath))
        {
            _lastScriptName = null;
            HasLastScript = false;
            ProjectScriptStatus = state.Kind == WorkspaceKind.Project ? "项目配置不可用" : "当前不是项目模式";
            return;
        }

        if (state.ConfigError is not null)
        {
            ProjectScriptStatus = $"项目配置错误：{state.ConfigError}";
            RefreshRunTargets();
            return;
        }

        string text;
        try
        {
            text = File.ReadAllText(configPath, Encoding.UTF8);
        }
        catch
        {
            text = "";
        }

        foreach (var entry in ProjectScriptIndex.Parse(text))
        {
            ProjectScripts.Add(entry);
        }

        var last = _lastScriptName is null
            ? null
            : ProjectScripts.FirstOrDefault(e =>
                !e.IsEnvironmentScript && string.Equals(e.Name, _lastScriptName, StringComparison.Ordinal));

        _lastScriptName = last?.Name;
        HasLastScript = last is not null;
        if (last is not null)
        {
            ActiveProjectScript = last;
        }
        else
        {
            ProjectScriptStatus = ProjectScripts.Count == 0 ? "项目未声明脚本" : "未选择脚本（上次脚本已失效）";
        }

        RefreshRunTargets();
        if (_lspClient.IsRunning)
        {
            _ = RefreshTestsAsync();
        }
    }

    public void RefreshRunTargets()
    {
        var previousId = SelectedRunTarget?.Id;
        var items = new List<RunTargetOption>();
        var workspace = _activeProjectContext;

        if (workspace.Kind == WorkspaceKind.Project && workspace.ConfigError is { } configError)
        {
            items.Add(new RunTargetOption(
                "project:invalid",
                RunTargetKind.ProjectEntry,
                "项目配置错误",
                configError,
                IsSupported: false,
                UnsupportedReason: configError));
        }
        else if (workspace.Kind == WorkspaceKind.Project && workspace.ProjectConfig is { } config)
        {
            if (!string.IsNullOrWhiteSpace(config.Main))
            {
                items.Add(new RunTargetOption(
                    "project:entry",
                    RunTargetKind.ProjectEntry,
                    $"项目入口 ({config.Main})",
                    $"运行项目 main 入口：{config.Main}"));
            }
            else
            {
                items.Add(new RunTargetOption(
                    "project:entry",
                    RunTargetKind.ProjectEntry,
                    "项目入口（未配置）",
                    "o8package.json 未声明 main 字段",
                    IsSupported: false,
                    UnsupportedReason: "请在 o8package.json 中配置 main 入口，或选择当前文件/脚本"));
            }
        }

        if (ActiveTab is { } tab)
        {
            if (tab.IsOld8File)
            {
                items.Add(new RunTargetOption(
                    "file:current",
                    RunTargetKind.CurrentFile,
                    $"当前文件 ({tab.Title})",
                    $"运行当前打开的文件：{tab.FilePath}"));
            }
            else
            {
                items.Add(new RunTargetOption(
                    "file:current",
                    RunTargetKind.CurrentFile,
                    $"当前文件 ({tab.Title})",
                    $"当前文档 {tab.Title} 不是 .old8 源码",
                    IsSupported: false,
                    UnsupportedReason: "仅支持运行 .old8 源码文件"));
            }
        }

        foreach (var script in ProjectScripts)
        {
            items.Add(new RunTargetOption(
                $"script:{script.DisplayLabel}",
                RunTargetKind.ProjectScript,
                $"脚本：{script.DisplayLabel}",
                script.MaskedCommand,
                IsSupported: !script.IsEnvironmentScript,
                UnsupportedReason: script.IsEnvironmentScript ? "环境内脚本当前 CLI 不合并执行" : null,
                ScriptEntry: script));
        }

        RunTargets.Clear();
        foreach (var item in items)
        {
            RunTargets.Add(item);
        }

        SelectedRunTarget = (previousId is not null ? RunTargets.FirstOrDefault(t => t.Id == previousId) : null)
                            ?? RunTargets.FirstOrDefault(t => t.IsSupported)
                            ?? RunTargets.FirstOrDefault();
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
        AvailableEnvironments.Clear();
        AvailableEnvironments.Add(DefaultEnvironmentLabel);
        foreach (var env in environments)
        {
            AvailableEnvironments.Add(env);
        }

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
        if (_interpreterSession is not null &&
            !string.Equals(_sessionRoot, context.RootDirectory, StringComparison.OrdinalIgnoreCase))
        {
            CloseInterpreterSession("项目已切换，旧解释会话已关闭；下次发送将重新打开。");
        }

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

} 
