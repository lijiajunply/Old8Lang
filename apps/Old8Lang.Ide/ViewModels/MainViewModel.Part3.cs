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
    /// <summary>
    /// 为部分禁用原因补充当前预设下的替代入口提示。
    /// </summary>
    private static string? DecorateDisabledReason(string? reason)
    {
        return reason;
    }

    /// <summary>
    /// 菜单与快捷键入口：先按当前上下文解析合成命令（F5 → 启动/继续），再走统一注册表执行与可用性检查。
    /// </summary>
    public Task<bool> ExecuteShortcutCommandAsync(string commandId)
    {
        var resolved = ShortcutBindingTable.ResolveCommandId(commandId, BuildCommandContext());
        return ExecuteCommandAsync(resolved);
    }

    /// <summary>
    /// 更新状态栏中的连续按键提示；传入 null 时仅当当前消息仍是本提示才恢复为「就绪」。
    /// </summary>
    public void SetShortcutHint(string? hint)
    {
        if (hint is null)
        {
            if (_activeShortcutHint is not null &&
                string.Equals(StatusBarMessage, _activeShortcutHint, StringComparison.Ordinal))
            {
                StatusBarMessage = "就绪";
            }

            _activeShortcutHint = null;
            return;
        }

        _activeShortcutHint = hint;
        StatusBarMessage = hint;
    }

    public IReadOnlyList<string> RecentFiles => _recentFiles;
    public IReadOnlyList<string> RecentCommandIds => _recentCommandIds;

    private void RecordRecentFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        _recentFiles.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
        _recentFiles.Insert(0, filePath);
        if (_recentFiles.Count > 20)
        {
            _recentFiles.RemoveRange(20, _recentFiles.Count - 20);
        }
    }

    private void RecordRecentCommand(string commandId)
    {
        if (string.IsNullOrWhiteSpace(commandId) ||
            commandId is IdeCommandRegistry.SearchEverywhere or IdeCommandRegistry.SearchCommands or IdeCommandRegistry.EditContextActions)
        {
            return;
        }

        _recentCommandIds.RemoveAll(id => string.Equals(id, commandId, StringComparison.Ordinal));
        _recentCommandIds.Insert(0, commandId);
        if (_recentCommandIds.Count > 16)
        {
            _recentCommandIds.RemoveRange(16, _recentCommandIds.Count - 16);
        }
    }

    private void RegisterCommandHandlers()
    {
        CommandRegistry.BindHandler(IdeCommandRegistry.SearchEverywhere, OpenUnifiedSearch);
        CommandRegistry.BindHandler(IdeCommandRegistry.SearchCommands, OpenCommandPalette);
        CommandRegistry.BindHandler(IdeCommandRegistry.SearchInProject, ShowProjectSearch);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditContextActions, () => ContextActionsRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditNavigateBack, NavigateBackAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditNavigateForward, NavigateForwardAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditGoToLastEdit, GoToLastEditAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditRecentLocations, OpenRecentLocationsAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditCallHierarchy, ShowCallHierarchyAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditTypeHierarchy, ShowTypeHierarchyAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ProjectInspect, InspectCurrentProjectAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ProjectCancelInspection, () =>
        {
            CancelProjectInspection();
            return Task.CompletedTask;
        });
        CommandRegistry.BindHandler(IdeCommandRegistry.EditExpandSelection, () =>
        {
            if (ActiveTab is DocumentTabViewModel stillTab)
            {
                var snapshot = GetDecorationsForFile(stillTab.FilePath);
                var parent = GetParentSelectionRange(
                    Math.Max(0, stillTab.CaretLine - 1),
                    Math.Max(0, stillTab.CaretColumn - 1),
                    Math.Max(0, stillTab.CaretLine - 1),
                    Math.Max(0, stillTab.CaretColumn - 1), "expand");
                if (parent is not null)
                {
                    NavigateToLocationRequested?.Invoke(
                        stillTab.FilePath,
                        parent.Start.Line + 1,
                        parent.Start.Character + 1);
                }
                else if (snapshot is null)
                {
                    StatusBarMessage = "语言服务未提供选择范围";
                }
            }

            return Task.CompletedTask;
        });
        CommandRegistry.BindHandler(IdeCommandRegistry.EditShrinkSelection, () =>
        {
            if (ActiveTab is DocumentTabViewModel stillTab)
            {
                var parent = GetParentSelectionRange(
                    Math.Max(0, stillTab.CaretLine - 1),
                    Math.Max(0, stillTab.CaretColumn - 1),
                    Math.Max(0, stillTab.CaretLine - 1),
                    Math.Max(0, stillTab.CaretColumn - 1), "shrink");
                if (parent is not null)
                {
                    NavigateToLocationRequested?.Invoke(
                        stillTab.FilePath,
                        parent.Start.Line + 1,
                        parent.Start.Character + 1);
                }
                else
                {
                    StatusBarMessage = "语言服务未提供选择范围";
                }
            }

            return Task.CompletedTask;
        });

        CommandRegistry.BindHandler(IdeCommandRegistry.FileOpen, () => OpenFileDialogRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.FileNewProject, OpenNewProject);
        CommandRegistry.BindHandler(IdeCommandRegistry.FileOpenFolder, () => OpenFolderDialogRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.FileSave, SaveActiveDocumentAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.FileSaveAs, () => SaveAsDialogRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.FileSaveAll, SaveAllAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.FileReload, ReloadActiveDocumentAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.FileCloseTab, () => CloseTabAsync(ActiveTab));

        CommandRegistry.BindHandler(IdeCommandRegistry.EditFormat, FormatActiveDocumentAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditToggleComment, () => ToggleCommentRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditCommentLines, () => CommentLinesRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditUncommentLines, () => UncommentLinesRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditComplete, () => CompleteRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditFind, () => FindRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditReplace, () => ReplaceRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditGoToLine, () => GoToLineRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditGoToDefinition, () =>
            ActiveTab is not null ? GoToDefinitionAsync(Math.Max(0, ActiveTab.CaretLine - 1), Math.Max(0, ActiveTab.CaretColumn - 1)) : Task.CompletedTask);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditFindReferences, () =>
            ActiveTab is not null ? FindReferencesAsync(Math.Max(0, ActiveTab.CaretLine - 1), Math.Max(0, ActiveTab.CaretColumn - 1)) : Task.CompletedTask);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditRename, () => RenameSymbolRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditChangeSignatureImpact, () => ChangeSignatureImpactRequested?.Invoke());
        CommandRegistry.BindHandler(IdeCommandRegistry.EditToggleFormMode, ToggleFormMode);

        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleLeftSidebar, ToggleLeftSidebar);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleBottomArea, ToggleBottomDebugArea);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleRightInspector, ToggleRightInspector);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewShowOutput, ShowOutputOrBuildPanel);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewShowProblems, ShowProblemsPanel);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewShowTests, ShowTestsPanel);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewShowSession, ShowSessionPanel);
        CommandRegistry.BindHandler(IdeCommandRegistry.SessionRunSelection, RunSelectionInSession);
        CommandRegistry.BindHandler(IdeCommandRegistry.SessionReset, ResetInterpreterSessionAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.SessionCancelExecution, CancelSessionExecutionAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.SessionStop, StopInterpreterSession);
        CommandRegistry.BindHandler(IdeCommandRegistry.TestRefresh, RefreshTestsAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.TestRunAll, RunAllTestsAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.TestRunSelected, RunSelectedTestAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.TestDebugSelected, DebugSelectedTestAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.TestRerunFailed, RerunFailedTestsAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewNextProblem, () => NavigateProblemAsync(next: true));
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewPreviousProblem, () => NavigateProblemAsync(next: false));
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleNavFiles, () => ToggleLeftNavTab(0));
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleNavOutline, () => ToggleLeftNavTab(1));
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleNavSearch, () => ToggleLeftNavTab(2));
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleNavDebug, () => ToggleLeftNavTab(3));
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleDensity, ToggleDensity);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleTheme, ToggleTheme);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleHighContrast, ToggleHighContrast);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleReducedMotion, ToggleReducedMotion);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewToggleDoubleShift, ToggleDoubleShiftSearch);
        CommandRegistry.BindHandler(IdeCommandRegistry.ViewResetLayout, ResetLayout);
        CommandRegistry.BindHandler(IdeCommandRegistry.AppOpenSettings, ToggleSettings);

        CommandRegistry.BindHandler(IdeCommandRegistry.RunStart, RunAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.RunStop, StopRun);
        CommandRegistry.BindHandler(IdeCommandRegistry.RunProjectEntry, RunProjectEntryAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.RunLastScript, RunLastScriptAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.BuildStart, BuildAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.RunSyntaxCheck, SyntaxCheckAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.RunProfile, ProfileAsync);

        CommandRegistry.BindHandler(IdeCommandRegistry.DebugStart, StartDebugAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugStop, StopDebugAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugContinue, DebugContinueAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugPause, DebugPauseAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugStepOver, DebugStepOverAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugStepIn, DebugStepInAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugStepOut, DebugStepOutAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.DebugToggleBreakpoint, () =>
            ActiveTab is { IsOld8File: true, IsReadOnly: false }
                ? ToggleBreakpointAsync(ActiveTab.FilePath, Math.Max(1, ActiveTab.CaretLine))
                : Task.CompletedTask);

        CommandRegistry.BindHandler(IdeCommandRegistry.ServiceRestartLsp, RestartLspAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ServiceRestartWorker, RestartWorkerAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ServiceShowIndexStatus, ShowWorkspaceIndexStatusAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ServiceContinueIndex, ContinueWorkspaceIndexAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.ServiceRebuildIndex, RebuildWorkspaceIndexAsync);
    }

    private async Task<IReadOnlyList<SearchSymbolCandidate>> SearchSymbolsForUnifiedSearchAsync(string query, CancellationToken ct)
    {
        var results = new List<SearchSymbolCandidate>();
        var root = _workspaceService.Current.RootDirectory;

        // 1. 当前文档大纲符号（即使离线/跨工作区也能即时定位）
        if (ActiveTab is { } activeTab && DocumentOutline.Count > 0)
        {
            var rel = !string.IsNullOrWhiteSpace(root) &&
                      activeTab.FilePath.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? Path.GetRelativePath(root, activeTab.FilePath).Replace('\\', '/')
                : activeTab.Title;
            FlattenOutlineSymbols(DocumentOutline, activeTab.FilePath, rel, container: null, results);
        }

        // 2. LSP 工作区符号
        if (_lspClient.IsRunning)
        {
            var lspSymbols = await _lspClient.RequestWorkspaceSymbolsAsync(query, ct);
            foreach (var sym in lspSymbols)
            {
                var path = LspClient.FromDocumentUri(sym.Location.Uri);
                var rel = !string.IsNullOrWhiteSpace(root) &&
                          path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                    ? Path.GetRelativePath(root, path).Replace('\\', '/')
                    : Path.GetFileName(path);
                results.Add(new SearchSymbolCandidate(
                    sym.Name,
                    sym.ContainerName,
                    path,
                    rel,
                    sym.Location.Range.Start.Line + 1,
                    sym.Location.Range.Start.Character + 1,
                    sym.Kind));
            }
        }

        return results;
    }

    private static void FlattenOutlineSymbols(
        IEnumerable<LspDocumentSymbol> symbols,
        string filePath,
        string relativePath,
        string? container,
        List<SearchSymbolCandidate> output)
    {
        foreach (var sym in symbols)
        {
            output.Add(new SearchSymbolCandidate(
                sym.Name,
                container,
                filePath,
                relativePath,
                sym.SelectionRange.Start.Line + 1,
                sym.SelectionRange.Start.Character + 1,
                sym.Kind));
            if (sym.Children is { Count: > 0 })
            {
                FlattenOutlineSymbols(sym.Children, filePath, relativePath, sym.Name, output);
            }
        }
    }

    private async Task<bool> ExecuteUnifiedSearchItemAsync(UnifiedSearchItem item)
    {
        switch (item.Kind)
        {
            case UnifiedSearchItemKind.File or UnifiedSearchItemKind.RecentFile when !string.IsNullOrWhiteSpace(item.FilePath):
                await OpenFileAsync(item.FilePath);
                if (item.Line > 0)
                {
                    NavigateToLocationRequested?.Invoke(item.FilePath, item.Line, Math.Max(1, item.Column));
                }
                else
                {
                    FocusEditorRequested?.Invoke();
                }

                return true;

            case UnifiedSearchItemKind.Symbol when !string.IsNullOrWhiteSpace(item.FilePath):
                await JumpToSourceAsync(item.FilePath, Math.Max(1, item.Line), Math.Max(1, item.Column));
                return true;

            case UnifiedSearchItemKind.Command or UnifiedSearchItemKind.RecentCommand when !string.IsNullOrWhiteSpace(item.CommandId):
                return await ExecuteCommandAsync(item.CommandId);

            default:
                return false;
        }
    }

    [RelayCommand]
    public void ClearConsoleOutput() => ClearOutput();

    public void UpdateCaretContext(int line, int column)
    {
        CaretPositionText = $"Ln {line}, Col {column}";
        CurrentSymbolName = FindEnclosingSymbolName(DocumentOutline, line - 1) ?? "";
    }

    private static string? FindEnclosingSymbolName(IEnumerable<LspDocumentSymbol> symbols, int zeroBasedLine)
    {
        foreach (var sym in symbols)
        {
            if (zeroBasedLine >= sym.Range.Start.Line && zeroBasedLine <= sym.Range.End.Line)
            {
                if (sym.Children is { Count: > 0 })
                {
                    var child = FindEnclosingSymbolName(sym.Children, zeroBasedLine);
                    if (!string.IsNullOrEmpty(child))
                    {
                        return $"{sym.Name} › {child}";
                    }
                }

                return sym.Name;
            }
        }

        return null;
    }

    [ObservableProperty]
    private string _hoverInfoText = "";

    [ObservableProperty]
    private string _signatureHelpText = "";

    [ObservableProperty]
    private string _signatureHelpPrefix = "";

    [ObservableProperty]
    private string _signatureHelpActiveParameter = "";

    [ObservableProperty]
    private string _signatureHelpSuffix = "";

    [ObservableProperty]
    private string _signatureHelpParameterLabel = "";

    public IReadOnlyList<string> SeverityFilterOptions { get; } = ["全部", "错误", "警告"];

    public event Action<string, int, int>? NavigateToLocationRequested;
    public event Action? EditorDecorationsChanged;
    public event Action? LayoutResetRequested;
    public event Action? FocusEditorRequested;
    public event Action? OpenFileDialogRequested;
    public event Action? OpenFolderDialogRequested;
    public event Action? SaveAsDialogRequested;
    public event Action? ToggleCommentRequested;
    public event Action? CommentLinesRequested;
    public event Action? UncommentLinesRequested;
    public event Action? CompleteRequested;
    public event Action? RunSelectionInSessionRequested;
    public event Action? RenameSymbolRequested;
    public event Action? ChangeSignatureImpactRequested;
    public event Action? ContextActionsRequested;
    public event Action? FindRequested;
    public event Action? ReplaceRequested;
    public event Action? GoToLineRequested;

    partial void OnSelectedModeChanged(ExecutionMode value)
    {
        if (value == ExecutionMode.Interpreter && RightTabIndex != 0)
        {
            RightTabIndex = 0;
        }

        Debug.IsIlModeBlocked = value == ExecutionMode.Il;
        if (!_isSwitchingProjectContext) RememberCurrentSelection();
        OnPropertyChanged(nameof(CanStartDebug));
        OnPropertyChanged(nameof(DebugStartTooltip));
        OnPropertyChanged(nameof(ActiveContextSummary));
        UpdateStaleState();
        if (!_isSwitchingProjectContext)
        {
            OnProjectRootOrModeInvalidated();
            if (_lspClient.IsRunning)
            {
                _ = PushProjectConfigurationAsync();
                _ = RefreshDocumentDecorationsAsync();
            }
        }
    }

    partial void OnSelectedEnvironmentChanged(string value)
    {
        if (_interpreterSession is not null)
        {
            CloseInterpreterSession("项目环境已切换，旧解释会话已关闭；下次发送将重新打开。");
        }

        if (!_isSwitchingProjectContext &&
            SelectedEnvironment != DefaultEnvironmentLabel &&
            _activeProjectContext.ProjectConfig is { } project &&
            project.Old8Lang.Environments.ContainsKey(value))
        {
            SelectedMode = _workspaceService.ResolveExecutionMode(
                new RunConfiguration
                {
                    EnvironmentName = value,
                    ExplicitMode = null
                },
                _activeProjectContext);
        }

        if (!_isSwitchingProjectContext) RememberCurrentSelection();
        OnPropertyChanged(nameof(ActiveContextSummary));
        UpdateStaleState();
    }
} 
