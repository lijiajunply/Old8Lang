using Avalonia;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Services;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    partial void OnPreprocessorSymbolsTextChanged(string value)
    {
        _ = value;
        UpdateStaleState();
    }
    partial void OnLspTraceEnabledChanged(bool value) => _lspClient.TraceEnabled = value;

    partial void OnActiveTabChanging(DocumentTabViewModel? oldValue, DocumentTabViewModel? newValue)
    {
        if (!ReferenceEquals(oldValue, newValue))
        {
            oldValue?.EnvForm?.MaskAllRevealed();
            oldValue?.ProjectForm?.MaskAllRevealed();
        }
    }

    partial void OnActiveTabChanged(DocumentTabViewModel? value)
    {
        _documentEditService.CancelPending();
        OnPropertyChanged(nameof(ActiveDocumentBreadcrumb));
        OnPropertyChanged(nameof(WorkspaceDisplayName));
        UpdateActiveProjectContext(value?.FilePath);
        RefreshRunTargets();
        if (value is null)
        {
            Ast.Clear();
            Artifact.SetActiveDocument(false);
            DocumentOutline.Clear();
            CurrentSymbolName = "";
            CaretPositionText = "Ln 1, Col 1";
            return;
        }

        Artifact.SetActiveDocument(value.IsOld8File, value.Title);

        if (!value.IsOld8File)
        {
            Ast.SetUnsupportedFile(value.Title);
        }
        else if (value.IsReadOnly)
        {
            Ast.Clear("只读源码暂不支持实时 AST");
        }
        else
        {
            Ast.PrepareForDocument();
            UpdateStaleState();
        }

        EnsureFormModels(value);
        RefreshLocalDocumentState(value);
        UpdateCaretContext(value.CaretLine, value.CaretColumn);
        _ = _lspDocumentSession.RefreshActiveDocumentIntelligenceAsync(value);
        Profiler.CheckSourceHash(ComputeTextHash(value.Document.Text));
        if (value.IsOld8File && !value.IsReadOnly)
        {
            _ = RefreshDocumentDecorationsAsync(value);
        }
        else
        {
            EditorDecorationsChanged?.Invoke();
        }
    }

    public Task InitializeAsync() => _startupService.InitializeAsync();

    void IStartupHost.ApplyGlobalSettings(IdeSettings settings)
    {
        ApplyGlobalSettings(settings, persist: false);
        Settings.LoadFrom(CurrentSettings);
    }

    IdeSettings IStartupHost.CurrentSettings => CurrentSettings;

    void IStartupHost.ApplyUiPreferences(IdeUiPreferences preferences)
    {
        LeftPaneWidth = preferences.LeftPaneWidth;
        RightPaneWidth = preferences.RightPaneWidth;
        BottomPaneHeight = preferences.BottomPaneHeight;
        IsLeftSidebarVisible = preferences.IsLeftSidebarVisible;
        IsRightInspectorVisible = preferences.IsRightInspectorVisible;
        IsBottomDebugAreaVisible = preferences.IsBottomDebugAreaVisible;
        LeftTabIndex = preferences.LeftTabIndex;
        RightTabIndex = preferences.RightTabIndex;
        BottomTabIndex = preferences.BottomTabIndex;
    }

    void IStartupHost.ApplyStartupAppearance() =>
        IdeAppearance.Apply(
            Application.Current,
            ThemePreference,
            DensityPreference,
            HighContrastEnabled,
            MotionPreference,
            window: null,
            useIslandsLayout: UseIslandsLayout,
            enableWindowTransparency: EnableWindowTransparency);

    ExecutionMode IStartupHost.SelectedMode
    {
        get => SelectedMode;
        set => SelectedMode = value;
    }

    string IStartupHost.PreprocessorSymbolsText
    {
        get => PreprocessorSymbolsText;
        set => PreprocessorSymbolsText = value;
    }

    string IStartupHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    void IStartupHost.RestoreBreakpoints(IReadOnlyList<PersistedBreakpoint> breakpoints)
    {
        foreach (var bp in breakpoints)
        {
            Debug.Breakpoints.Add(new BreakpointItemViewModel
            {
                FilePath = bp.FilePath,
                Line = bp.Line,
                Enabled = bp.Enabled,
                Condition = bp.Condition,
                HitCondition = bp.HitCondition,
                LogMessage = bp.LogMessage
            });
        }
    }

    void IStartupHost.RestoreRecentFiles(IReadOnlyList<string> recentFiles) =>
        _recentHistoryService.RestoreRecentFiles(recentFiles);

    void IStartupHost.RestoreLastScript(string? lastScriptName)
    {
        _lastScriptName = lastScriptName;
        HasLastScript = !string.IsNullOrWhiteSpace(_lastScriptName);
    }

    Task IStartupHost.OpenFolderAsync(string folderPath) => OpenFolderAsync(folderPath);

    Task IStartupHost.OpenFileAsync(string filePath) => OpenFileAsync(filePath);

    IReadOnlyList<DocumentTabViewModel> IStartupHost.OpenTabs => OpenTabs;

    DocumentTabViewModel? IStartupHost.ActiveTab
    {
        get => ActiveTab;
        set => ActiveTab = value;
    }

    string IStartupHost.LspStatusText
    {
        get => LspStatusText;
        set => LspStatusText = value;
    }
}
