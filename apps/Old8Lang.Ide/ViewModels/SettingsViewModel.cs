using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

/// <summary>
/// 统一设置中心视图模型（Cmd/Ctrl+,）。
/// 所有修改立即生效并通知宿主持久化到全局 <c>settings.json</c>。
/// </summary>
public sealed partial class SettingsViewModel : ViewModelBase
{
    private readonly IdeCommandRegistry _commandRegistry;
    private readonly Action<IdeSettings> _onSettingsChanged;
    private readonly Action _onResetLayout;
    private readonly Func<Task> _onRestartLsp;
    private readonly Func<Task> _onRestartWorker;
    private readonly Func<Task>? _onContinueIndex;
    private readonly Func<Task>? _onRebuildIndex;
    private readonly Func<string>? _indexStatusProvider;
    private readonly Func<IdeCommandContext> _contextProvider;
    private readonly IdePlatform _platform;
    private readonly List<ShortcutReferenceItem> _allShortcuts = [];
    private HashSet<string> _matchedEntryIds = new(StringComparer.Ordinal);
    private bool _suppressApply;
    private ShortcutPreset _appliedShortcutPreset = ShortcutPreset.VSCode;
    private Dictionary<string, string> _diagnosticRules = new(StringComparer.OrdinalIgnoreCase);

    public SettingsViewModel(
        IdeCommandRegistry commandRegistry,
        string settingsFilePath,
        Action<IdeSettings> onSettingsChanged,
        Action onResetLayout,
        Func<Task> onRestartLsp,
        Func<Task> onRestartWorker,
        Func<IdeCommandContext>? contextProvider = null,
        IdePlatform? platform = null,
        Func<Task>? onContinueIndex = null,
        Func<Task>? onRebuildIndex = null,
        Func<string>? indexStatusProvider = null)
    {
        _commandRegistry = commandRegistry;
        SettingsFilePath = settingsFilePath;
        _onSettingsChanged = onSettingsChanged;
        _onResetLayout = onResetLayout;
        _onRestartLsp = onRestartLsp;
        _onRestartWorker = onRestartWorker;
        _onContinueIndex = onContinueIndex;
        _onRebuildIndex = onRebuildIndex;
        _indexStatusProvider = indexStatusProvider;
        _platform = platform ?? ShortcutFormatting.DetectCurrentPlatform();
        _contextProvider = contextProvider ?? (() => new IdeCommandContext
        {
            ShortcutPreset = _appliedShortcutPreset,
            Platform = _platform,
            IsMacOs = _platform == IdePlatform.MacOs
        });

        RefreshShortcutReference();
    }

    public event Action? Opened;
    public event Action? Closed;
    public event Action? CompletionHistoryClearRequested;

    [RelayCommand]
    public void ClearCompletionHistory()
        => CompletionHistoryClearRequested?.Invoke();

    public string SettingsFilePath { get; }

    public ObservableCollection<ShortcutReferenceItem> FilteredShortcuts { get; } = [];
    public ObservableCollection<ShortcutPresetChange> ShortcutPresetChanges { get; } = [];

    public IReadOnlyList<SettingsChoice<ShortcutPreset>> ShortcutPresetChoices { get; } =
    [
        new(ShortcutPreset.VSCode, "VS Code（默认）"),
        new(ShortcutPreset.VS, "VS")
    ];

    public IReadOnlyList<SettingsChoice<UiThemePreference>> ThemeChoices { get; } =
    [
        new(UiThemePreference.System, "跟随系统"),
        new(UiThemePreference.Light, "浅色"),
        new(UiThemePreference.Dark, "深色")
    ];

    public IReadOnlyList<SettingsChoice<UiDensity>> DensityChoices { get; } =
    [
        new(UiDensity.Standard, "标准"),
        new(UiDensity.Compact, "紧凑")
    ];

    public IReadOnlyList<SettingsChoice<UiMotionPreference>> MotionChoices { get; } =
    [
        new(UiMotionPreference.System, "跟随系统"),
        new(UiMotionPreference.Normal, "正常动效"),
        new(UiMotionPreference.Reduced, "减少动画")
    ];

    public IReadOnlyList<int> TabSizeChoices { get; } = [2, 4, 8];
    public IReadOnlyList<string> DiagnosticLevelChoices { get; } = ["error", "warning", "information", "hint"];

    public IReadOnlyList<ExecutionMode> ExecutionModeChoices { get; } =
        [ExecutionMode.Interpreter, ExecutionMode.Vm, ExecutionMode.Il];

    public IReadOnlyList<ExecutionMode> DebugModeChoices { get; } =
        [ExecutionMode.Vm, ExecutionMode.Interpreter];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string SearchQuery { get; set; } = "";

    [ObservableProperty]
    public partial string SelectedCategoryId { get; set; } = SettingsSearchIndex.CategoryAppearance;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "";

    [ObservableProperty]
    public partial string WorkspaceIndexStatusText { get; set; } = "索引: 未连接";

    // 外观与布局
    [ObservableProperty]
    public partial SettingsChoice<UiThemePreference> SelectedThemeChoice { get; set; } = new(UiThemePreference.System, "跟随系统");

    [ObservableProperty]
    public partial SettingsChoice<UiDensity> SelectedDensityChoice { get; set; } = new(UiDensity.Standard, "标准");

    [ObservableProperty]
    public partial bool UseIslandsLayout { get; set; } = true;

    [ObservableProperty]
    public partial bool HighContrast { get; set; }

    [ObservableProperty]
    public partial bool EnableWindowTransparency { get; set; } = true;

    [ObservableProperty]
    public partial SettingsChoice<UiMotionPreference> SelectedMotionChoice { get; set; } = new(UiMotionPreference.System, "跟随系统");

    // 编辑器
    [ObservableProperty]
    public partial string EditorFontFamily { get; set; } = "";

    [ObservableProperty]
    public partial double EditorFontSize { get; set; } = EditorSettings.DefaultFontSize;

    [ObservableProperty]
    public partial int EditorTabSize { get; set; } = EditorSettings.DefaultTabSize;

    [ObservableProperty]
    public partial bool ConvertTabsToSpaces { get; set; } = true;

    [ObservableProperty]
    public partial bool WordWrap { get; set; }

    [ObservableProperty]
    public partial bool ShowLineNumbers { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowWhitespace { get; set; }

    [ObservableProperty]
    public partial bool FormatOnSave { get; set; }

    [ObservableProperty]
    public partial bool CompletionHistory { get; set; }

    [ObservableProperty]
    public partial bool ParameterHints { get; set; } = true;

    [ObservableProperty]
    public partial bool InferredTypeHints { get; set; }

    [ObservableProperty]
    public partial bool CodeLensReferences { get; set; } = true;

    [ObservableProperty]
    public partial bool DocumentHighlights { get; set; } = true;

    [ObservableProperty]
    public partial bool Folding { get; set; } = true;

    [ObservableProperty]
    public partial bool DocumentLinks { get; set; } = true;

    [ObservableProperty]
    public partial bool SemanticTokens { get; set; } = true;

    [ObservableProperty]
    public partial string DiagnosticsLevel { get; set; } = "warning";

    // 导航与快捷键
    [ObservableProperty]
    public partial bool DoubleShiftSearchEnabled { get; set; } = true;

    [ObservableProperty]
    public partial int DoubleShiftWindowMs { get; set; } = NavigationSettings.DefaultDoubleShiftWindowMs;

    [ObservableProperty]
    public partial SettingsChoice<ShortcutPreset> SelectedShortcutPresetChoice { get; set; } = new(ShortcutPreset.VSCode, "VS Code（默认）");

    [ObservableProperty]
    public partial bool HasPendingShortcutPresetChange { get; set; }

    [ObservableProperty]
    public partial string ShortcutPresetDiffSummary { get; set; } = "";

    // 运行与构建
    [ObservableProperty]
    public partial ExecutionMode DefaultExecutionMode { get; set; } = ExecutionMode.Interpreter;

    [ObservableProperty]
    public partial string DefaultPreprocessorSymbolsText { get; set; } = "";

    [ObservableProperty]
    public partial bool AutoSaveBeforeRun { get; set; } = true;

    [ObservableProperty]
    public partial bool FocusOutputOnRun { get; set; }

    // 调试
    [ObservableProperty]
    public partial ExecutionMode DefaultDebugMode { get; set; } = ExecutionMode.Vm;

    [ObservableProperty]
    public partial bool StopOnEntry { get; set; }

    [ObservableProperty]
    public partial string DefaultRemoteHost { get; set; } = DebugSettings.DefaultHost;

    [ObservableProperty]
    public partial int DefaultRemotePort { get; set; } = DebugSettings.DefaultPort;

    // 服务与诊断
    [ObservableProperty]
    public partial bool LspTraceEnabled { get; set; }

    [ObservableProperty]
    public partial string ToolCliPath { get; set; } = "";

    [ObservableProperty]
    public partial string ToolLspPath { get; set; } = "";

    [ObservableProperty]
    public partial string ToolWorkerPath { get; set; } = "";

    [ObservableProperty]
    public partial string ToolRepositoryRoot { get; set; } = "";

    // 分类选中态
    public bool IsAppearanceSelected => SelectedCategoryId == SettingsSearchIndex.CategoryAppearance;
    public bool IsEditorSelected => SelectedCategoryId == SettingsSearchIndex.CategoryEditor;
    public bool IsNavigationSelected => SelectedCategoryId == SettingsSearchIndex.CategoryNavigation;
    public bool IsRunSelected => SelectedCategoryId == SettingsSearchIndex.CategoryRun;
    public bool IsDebugSelected => SelectedCategoryId == SettingsSearchIndex.CategoryDebug;
    public bool IsServicesSelected => SelectedCategoryId == SettingsSearchIndex.CategoryServices;

    // 搜索过滤可见性
    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);
    public bool HasAnySearchMatch { get; internal set; } = true;
    public bool ShowEmptySearchState => HasSearchQuery && !HasAnySearchMatch;

    public bool ShowCategoryAppearance => !HasSearchQuery || HasCategoryMatch(SettingsSearchIndex.CategoryAppearance);
    public bool ShowCategoryEditor => !HasSearchQuery || HasCategoryMatch(SettingsSearchIndex.CategoryEditor);
    public bool ShowCategoryNavigation => !HasSearchQuery || HasCategoryMatch(SettingsSearchIndex.CategoryNavigation);
    public bool ShowCategoryRun => !HasSearchQuery || HasCategoryMatch(SettingsSearchIndex.CategoryRun);
    public bool ShowCategoryDebug => !HasSearchQuery || HasCategoryMatch(SettingsSearchIndex.CategoryDebug);
    public bool ShowCategoryServices => !HasSearchQuery || HasCategoryMatch(SettingsSearchIndex.CategoryServices);

    // 细分条目可见性（搜索时仅展示匹配项）
    public bool ShowAppearanceTheme => IsEntryVisible("appearance.theme");
    public bool ShowAppearanceDensity => IsEntryVisible("appearance.density");
    public bool ShowAppearanceIslands => IsEntryVisible("appearance.islands");
    public bool ShowAppearanceMainCard => ShowAppearanceTheme || ShowAppearanceDensity || ShowAppearanceIslands;
    public bool ShowAppearanceHighContrast => IsEntryVisible("appearance.highContrast");
    public bool ShowAppearanceTransparency => IsEntryVisible("appearance.transparency");
    public bool ShowAppearanceMotion => IsEntryVisible("appearance.motion");
    public bool ShowAppearanceResetLayout => IsEntryVisible("appearance.resetLayout");
    public bool ShowAppearanceA11yCard => ShowAppearanceHighContrast || ShowAppearanceTransparency || ShowAppearanceMotion || ShowAppearanceResetLayout;

    public bool ShowEditorFontFamily => IsEntryVisible("editor.fontFamily");
    public bool ShowEditorFontSize => IsEntryVisible("editor.fontSize");
    public bool ShowEditorTabSize => IsEntryVisible("editor.tabSize");
    public bool ShowEditorConvertTabs => IsEntryVisible("editor.convertTabsToSpaces");
    public bool ShowEditorTypographyCard => ShowEditorFontFamily || ShowEditorFontSize || ShowEditorTabSize || ShowEditorConvertTabs;
    public bool ShowEditorWordWrap => IsEntryVisible("editor.wordWrap");
    public bool ShowEditorLineNumbers => IsEntryVisible("editor.showLineNumbers");
    public bool ShowEditorWhitespace => IsEntryVisible("editor.showWhitespace");
    public bool ShowEditorFormatOnSave => IsEntryVisible("editor.formatOnSave");
    public bool ShowEditorBehaviorCard => ShowEditorWordWrap || ShowEditorLineNumbers || ShowEditorWhitespace || ShowEditorFormatOnSave;
    public bool ShowEditorIntelligenceCard => true;

    public bool ShowNavDoubleShift => IsEntryVisible("navigation.doubleShiftEnabled");
    public bool ShowNavDoubleShiftWindow => IsEntryVisible("navigation.doubleShiftWindowMs");
    public bool ShowNavDoubleShiftCard => ShowNavDoubleShift || ShowNavDoubleShiftWindow;
    public bool ShowNavShortcutPreset => IsEntryVisible("navigation.shortcutPreset") || HasPendingShortcutPresetChange;
    public bool ShowShortcutPresetDiff => HasPendingShortcutPresetChange;
    public bool HasShortcutPresetChanges => ShortcutPresetChanges.Count > 0;
    public bool ShowNavShortcuts => IsEntryVisible("navigation.shortcuts") || FilteredShortcuts.Count > 0;
    public string AppliedShortcutPresetDisplay => ShortcutBindingTable.GetPresetDisplayName(_appliedShortcutPreset);
    public string ShortcutPresetHintText =>
        $"当前生效：{AppliedShortcutPresetDisplay}。切换前会列出将改变用途的键；应用后立即生效并保存到用户设置。当前平台：{PlatformDisplayName}";
    public string PlatformDisplayName => _platform switch
    {
        IdePlatform.MacOs => "macOS",
        IdePlatform.Windows => "Windows",
        IdePlatform.Linux => "Linux",
        _ => _platform.ToString()
    };

    public bool ShowRunDefaultMode => IsEntryVisible("run.defaultMode");
    public bool ShowRunPreprocessor => IsEntryVisible("run.preprocessorSymbols");
    public bool ShowRunAutoSave => IsEntryVisible("run.autoSaveBeforeRun");
    public bool ShowRunFocusOutput => IsEntryVisible("run.focusOutputOnRun");

    public bool ShowDebugDefaultMode => IsEntryVisible("debug.defaultMode");
    public bool ShowDebugStopOnEntry => IsEntryVisible("debug.stopOnEntry");
    public bool ShowDebugRemoteAddress => IsEntryVisible("debug.remoteAddress");

    public bool ShowServicesLspTrace => IsEntryVisible("services.lspTrace");
    public bool ShowServicesActions => IsEntryVisible("services.actions");
    public bool ShowServicesToolPaths => IsEntryVisible("services.toolPaths");
    public bool ShowServicesRepositoryRoot => IsEntryVisible("services.repositoryRoot");
    public bool ShowServicesToolPathsCard => ShowServicesToolPaths || ShowServicesRepositoryRoot;

    public string CurrentCategoryTitle =>
        SettingsSearchIndex.Categories.FirstOrDefault(c => c.Id == SelectedCategoryId)?.Title ?? "设置";

    public string CurrentCategorySubtitle =>
        SettingsSearchIndex.Categories.FirstOrDefault(c => c.Id == SelectedCategoryId)?.Subtitle ?? "";

    internal bool SuppressApply
    {
        get => _suppressApply;
        set => _suppressApply = value;
    }

    internal Dictionary<string, string> DiagnosticRules
    {
        get => _diagnosticRules;
        set => _diagnosticRules = value;
    }

    internal ShortcutPreset AppliedShortcutPreset
    {
        get => _appliedShortcutPreset;
        set => _appliedShortcutPreset = value;
    }

    internal HashSet<string> MatchedEntryIds
    {
        get => _matchedEntryIds;
        set => _matchedEntryIds = value;
    }

    internal List<ShortcutReferenceItem> AllShortcuts => _allShortcuts;
    internal IdeCommandRegistry CommandRegistry => _commandRegistry;
    internal Func<IdeCommandContext> ContextProvider => _contextProvider;
    internal IdePlatform Platform => _platform;
    internal Action OnResetLayoutAction => _onResetLayout;
    internal Func<Task> OnRestartLspAsync => _onRestartLsp;
    internal Func<Task> OnRestartWorkerAsync => _onRestartWorker;
    internal Func<Task>? OnContinueIndexAsync => _onContinueIndex;
    internal Func<Task>? OnRebuildIndexAsync => _onRebuildIndex;
    internal Func<string>? IndexStatusProvider => _indexStatusProvider;

    internal void RaisePropertyChanged(string propertyName) => OnPropertyChanged(propertyName);

    internal void RaiseOpened() => Opened?.Invoke();

    internal void RaiseClosed() => Closed?.Invoke();

    public void LoadFrom(IdeSettings settings) => SettingsSnapshotMapper.LoadFrom(this, settings);
    public IdeSettings ToSettings() => SettingsSnapshotMapper.ToSettings(this);

    [RelayCommand]
    public void ApplyShortcutPreset() => SettingsShortcutCoordinator.ApplyShortcutPreset(this);

    [RelayCommand]
    public void CancelShortcutPreset() => SettingsShortcutCoordinator.CancelShortcutPreset(this);

    public void RefreshShortcutReference() => SettingsShortcutCoordinator.RefreshShortcutReference(this);

    private void BuildShortcutPresetDiff(ShortcutPreset target) =>
        SettingsShortcutCoordinator.BuildShortcutPresetDiff(this, target);

    internal void RefreshSearchFilter() => SettingsSearchFilterHelper.RefreshSearchFilter(this);

    private bool HasCategoryMatch(string categoryId) => SettingsSearchFilterHelper.HasCategoryMatch(this, categoryId);

    private bool IsEntryVisible(string entryId) => SettingsSearchFilterHelper.IsEntryVisible(this, entryId);

    internal void ClearPendingShortcutPresetDiff() =>
        SettingsSearchFilterHelper.ClearPendingShortcutPresetDiff(this);

    [RelayCommand]
    public void Open(string? categoryId = null) => SettingsActions.Open(this, categoryId);

    [RelayCommand]
    public void Close() => SettingsActions.Close(this);

    [RelayCommand]
    public void SelectCategory(string categoryId) => SettingsActions.SelectCategory(this, categoryId);

    [RelayCommand]
    public void ResetCurrentCategory() => SettingsActions.ResetCurrentCategory(this);

    [RelayCommand]
    public void ResetAllSettings() => SettingsActions.ResetAllSettings(this);

    [RelayCommand]
    public void ResetLayout() => SettingsActions.ResetLayout(this);

    [RelayCommand]
    public Task RestartLspAsync() => SettingsActions.RestartLspAsync(this);

    [RelayCommand]
    public Task RestartWorkerAsync() => SettingsActions.RestartWorkerAsync(this);

    public void RefreshWorkspaceIndexStatusText() => SettingsActions.RefreshWorkspaceIndexStatusText(this);

    [RelayCommand]
    public Task ContinueWorkspaceIndexAsync() => SettingsActions.ContinueWorkspaceIndexAsync(this);

    [RelayCommand]
    public Task RebuildWorkspaceIndexAsync() => SettingsActions.RebuildWorkspaceIndexAsync(this);

    partial void OnSearchQueryChanged(string value)
    {
        _ = value;
        RefreshSearchFilter();
    }

    partial void OnSelectedCategoryIdChanged(string value)
    {
        _ = value;
        OnPropertyChanged(nameof(IsAppearanceSelected));
        OnPropertyChanged(nameof(IsEditorSelected));
        OnPropertyChanged(nameof(IsNavigationSelected));
        OnPropertyChanged(nameof(IsRunSelected));
        OnPropertyChanged(nameof(IsDebugSelected));
        OnPropertyChanged(nameof(IsServicesSelected));
        OnPropertyChanged(nameof(CurrentCategoryTitle));
        OnPropertyChanged(nameof(CurrentCategorySubtitle));
    }

    partial void OnHasPendingShortcutPresetChangeChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(ShowNavShortcutPreset));
        OnPropertyChanged(nameof(ShowShortcutPresetDiff));
    }

    partial void OnSelectedShortcutPresetChoiceChanged(SettingsChoice<ShortcutPreset> value)
    {
        if (_suppressApply) return;
        var target = value?.Value ?? ShortcutPreset.VSCode;
        if (target == _appliedShortcutPreset)
        {
            ClearPendingShortcutPresetDiff();
            return;
        }

        BuildShortcutPresetDiff(target);
    }

    // 即时生效回调
    partial void OnSelectedThemeChoiceChanged(SettingsChoice<UiThemePreference> value) { _ = value; ApplyCurrentSettings(); }
    partial void OnSelectedDensityChoiceChanged(SettingsChoice<UiDensity> value) { _ = value; ApplyCurrentSettings(); }
    partial void OnUseIslandsLayoutChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnHighContrastChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnEnableWindowTransparencyChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnSelectedMotionChoiceChanged(SettingsChoice<UiMotionPreference> value) { _ = value; ApplyCurrentSettings(); }
    partial void OnEditorFontFamilyChanged(string value) { _ = value; ApplyCurrentSettings(); }
    partial void OnEditorFontSizeChanged(double value) { _ = value; ApplyCurrentSettings(); }
    partial void OnEditorTabSizeChanged(int value) { _ = value; ApplyCurrentSettings(); }
    partial void OnConvertTabsToSpacesChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnWordWrapChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnShowLineNumbersChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnShowWhitespaceChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnFormatOnSaveChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnCompletionHistoryChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnParameterHintsChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnInferredTypeHintsChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnCodeLensReferencesChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnDocumentHighlightsChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnFoldingChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnDocumentLinksChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnSemanticTokensChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnDiagnosticsLevelChanged(string value) { _ = value; ApplyCurrentSettings(); }
    partial void OnDoubleShiftSearchEnabledChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnDoubleShiftWindowMsChanged(int value) { _ = value; ApplyCurrentSettings(); }
    partial void OnDefaultExecutionModeChanged(ExecutionMode value) { _ = value; ApplyCurrentSettings(); }
    partial void OnDefaultPreprocessorSymbolsTextChanged(string value) { _ = value; ApplyCurrentSettings(); }
    partial void OnAutoSaveBeforeRunChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnFocusOutputOnRunChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnDefaultDebugModeChanged(ExecutionMode value) { _ = value; ApplyCurrentSettings(); }
    partial void OnStopOnEntryChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnDefaultRemoteHostChanged(string value) { _ = value; ApplyCurrentSettings(); }
    partial void OnDefaultRemotePortChanged(int value) { _ = value; ApplyCurrentSettings(); }
    partial void OnLspTraceEnabledChanged(bool value) { _ = value; ApplyCurrentSettings(); }
    partial void OnToolCliPathChanged(string value) { _ = value; ApplyCurrentSettings(); }
    partial void OnToolLspPathChanged(string value) { _ = value; ApplyCurrentSettings(); }
    partial void OnToolWorkerPathChanged(string value) { _ = value; ApplyCurrentSettings(); }
    partial void OnToolRepositoryRootChanged(string value) { _ = value; ApplyCurrentSettings(); }

    internal void ApplyCurrentSettings()
    {
        if (_suppressApply) return;
        _onSettingsChanged(ToSettings());
    }

}
