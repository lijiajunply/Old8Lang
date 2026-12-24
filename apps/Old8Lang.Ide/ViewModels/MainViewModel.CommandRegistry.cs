using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Services;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    private readonly RecentHistoryService _recentHistoryService = new();
    private readonly CommandExecutionService _commandExecutionService;
    public Task<bool> ExecuteShortcutCommandAsync(string commandId) =>
        _commandExecutionService.ExecuteShortcutCommandAsync(commandId);

    public void SetShortcutHint(string? hint) => _commandExecutionService.SetShortcutHint(hint);

    public IReadOnlyList<string> RecentFiles => _recentHistoryService.RecentFiles;
    public IReadOnlyList<string> RecentCommandIds => _recentHistoryService.RecentCommandIds;

    private void RecordRecentFile(string filePath) => _recentHistoryService.RecordRecentFile(filePath);

    private void RecordRecentCommand(string commandId) => _recentHistoryService.RecordRecentCommand(commandId);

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
        CommandRegistry.BindHandler(IdeCommandRegistry.ProjectChangeTrust, ChangeProjectTrustAsync);
        CommandRegistry.BindHandler(IdeCommandRegistry.EditExpandSelection, () =>
        {
            if (ActiveTab is { } stillTab)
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
            if (ActiveTab is { } stillTab)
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
    public partial string HoverInfoText { get; set; } = "";

    [ObservableProperty]
    public partial string SignatureHelpText { get; set; } = "";

    [ObservableProperty]
    public partial string SignatureHelpPrefix { get; set; } = "";

    [ObservableProperty]
    public partial string SignatureHelpActiveParameter { get; set; } = "";

    [ObservableProperty]
    public partial string SignatureHelpSuffix { get; set; } = "";

    [ObservableProperty]
    public partial string SignatureHelpParameterLabel { get; set; } = "";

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
        if (_interpreterSessionService.HasActiveSession)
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

    DocumentTabViewModel? IUnifiedSearchHost.ActiveTab => ActiveTab;

    System.Collections.ObjectModel.ObservableCollection<LspDocumentSymbol> IUnifiedSearchHost.DocumentOutline => DocumentOutline;

    Task IUnifiedSearchHost.OpenFileAsync(string filePath) => OpenFileAsync(filePath);

    Task IUnifiedSearchHost.JumpToSourceAsync(string filePath, int line, int column) =>
        JumpToSourceAsync(filePath, line, column);

    Task<bool> IUnifiedSearchHost.ExecuteCommandAsync(string commandId) => ExecuteCommandAsync(commandId);

    void IUnifiedSearchHost.NavigateToLocation(string filePath, int line, int column) =>
        NavigateToLocationRequested?.Invoke(filePath, line, column);

    void IUnifiedSearchHost.FocusEditor() => FocusEditorRequested?.Invoke();

    DocumentTabViewModel? ICommandExecutionHost.ActiveTab => ActiveTab;

    System.Collections.ObjectModel.ObservableCollection<DocumentTabViewModel> ICommandExecutionHost.OpenTabs => OpenTabs;

    System.Collections.ObjectModel.ObservableCollection<ProblemItemViewModel> ICommandExecutionHost.Problems => Problems;

    DebugViewModel ICommandExecutionHost.Debug => Debug;

    bool ICommandExecutionHost.IsRunning => IsRunning;

    bool ICommandExecutionHost.IsBuilding => IsBuilding;

    ExecutionMode ICommandExecutionHost.SelectedMode => SelectedMode;

    bool ICommandExecutionHost.HasLastScript => HasLastScript;

    ShortcutPreset ICommandExecutionHost.ShortcutPreset => ShortcutPreset;

    bool ICommandExecutionHost.IsLspRequestAvailable => IsLspRequestAvailable;

    string ICommandExecutionHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }
} 
