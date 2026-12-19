using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

public sealed record ShortcutReferenceItem(
    string Category,
    string Title,
    string Shortcut,
    string ScopeDisplay = "全局",
    string? PlatformAliases = null,
    string? DisabledReason = null,
    string CommandId = "",
    bool IsBound = true,
    int Stage = 0)
{
    public string DisabledReasonDisplay =>
        string.IsNullOrWhiteSpace(DisabledReason) ? "" : $"当前不可用：{DisabledReason}";

    public bool HasDisabledReason => !string.IsNullOrWhiteSpace(DisabledReason);

    public bool HasPlatformAliases => !string.IsNullOrWhiteSpace(PlatformAliases);

    public string ScopeLine => $"作用域：{ScopeDisplay}";

    public string PlatformAliasesLine => HasPlatformAliases ? $"平台别名：{PlatformAliases}" : "";

    public string StageLabel => Stage switch
    {
        1 => "A",
        2 => "B",
        3 => "C",
        _ => ""
    };
}

public sealed record SettingsChoice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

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
    private ShortcutPreset _appliedShortcutPreset = ShortcutPreset.Old8Lang;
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
        new(ShortcutPreset.Old8Lang, "Old8Lang（默认）"),
        new(ShortcutPreset.VisualStudio, "Visual Studio 2022")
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
    private bool _isOpen;

    [ObservableProperty]
    private string _searchQuery = "";

    [ObservableProperty]
    private string _selectedCategoryId = SettingsSearchIndex.CategoryAppearance;

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private string _workspaceIndexStatusText = "索引: 未连接";

    // 外观与布局
    [ObservableProperty]
    private SettingsChoice<UiThemePreference> _selectedThemeChoice = new(UiThemePreference.System, "跟随系统");

    [ObservableProperty]
    private SettingsChoice<UiDensity> _selectedDensityChoice = new(UiDensity.Standard, "标准");

    [ObservableProperty]
    private bool _useIslandsLayout = true;

    [ObservableProperty]
    private bool _highContrast;

    [ObservableProperty]
    private bool _enableWindowTransparency = true;

    [ObservableProperty]
    private SettingsChoice<UiMotionPreference> _selectedMotionChoice = new(UiMotionPreference.System, "跟随系统");

    // 编辑器
    [ObservableProperty]
    private string _editorFontFamily = "";

    [ObservableProperty]
    private double _editorFontSize = EditorSettings.DefaultFontSize;

    [ObservableProperty]
    private int _editorTabSize = EditorSettings.DefaultTabSize;

    [ObservableProperty]
    private bool _convertTabsToSpaces = true;

    [ObservableProperty]
    private bool _wordWrap;

    [ObservableProperty]
    private bool _showLineNumbers = true;

    [ObservableProperty]
    private bool _showWhitespace;

    [ObservableProperty]
    private bool _formatOnSave;

    [ObservableProperty]
    private bool _completionHistory;

    [ObservableProperty]
    private bool _parameterHints = true;

    [ObservableProperty]
    private bool _inferredTypeHints;

    [ObservableProperty]
    private bool _codeLensReferences = true;

    [ObservableProperty]
    private bool _documentHighlights = true;

    [ObservableProperty]
    private bool _folding = true;

    [ObservableProperty]
    private bool _documentLinks = true;

    [ObservableProperty]
    private bool _semanticTokens = true;

    [ObservableProperty]
    private string _diagnosticsLevel = "warning";

    // 导航与快捷键
    [ObservableProperty]
    private bool _doubleShiftSearchEnabled = true;

    [ObservableProperty]
    private int _doubleShiftWindowMs = NavigationSettings.DefaultDoubleShiftWindowMs;

    [ObservableProperty]
    private SettingsChoice<ShortcutPreset> _selectedShortcutPresetChoice =
        new(ShortcutPreset.Old8Lang, "Old8Lang（默认）");

    [ObservableProperty]
    private bool _hasPendingShortcutPresetChange;

    [ObservableProperty]
    private string _shortcutPresetDiffSummary = "";

    // 运行与构建
    [ObservableProperty]
    private ExecutionMode _defaultExecutionMode = ExecutionMode.Interpreter;

    [ObservableProperty]
    private string _defaultPreprocessorSymbolsText = "";

    [ObservableProperty]
    private bool _autoSaveBeforeRun = true;

    [ObservableProperty]
    private bool _focusOutputOnRun;

    // 调试
    [ObservableProperty]
    private ExecutionMode _defaultDebugMode = ExecutionMode.Vm;

    [ObservableProperty]
    private bool _stopOnEntry;

    [ObservableProperty]
    private string _defaultRemoteHost = DebugSettings.DefaultHost;

    [ObservableProperty]
    private int _defaultRemotePort = DebugSettings.DefaultPort;

    // 服务与诊断
    [ObservableProperty]
    private bool _lspTraceEnabled;

    [ObservableProperty]
    private string _toolCliPath = "";

    [ObservableProperty]
    private string _toolLspPath = "";

    [ObservableProperty]
    private string _toolWorkerPath = "";

    [ObservableProperty]
    private string _toolRepositoryRoot = "";

    // 分类选中态
    public bool IsAppearanceSelected => SelectedCategoryId == SettingsSearchIndex.CategoryAppearance;
    public bool IsEditorSelected => SelectedCategoryId == SettingsSearchIndex.CategoryEditor;
    public bool IsNavigationSelected => SelectedCategoryId == SettingsSearchIndex.CategoryNavigation;
    public bool IsRunSelected => SelectedCategoryId == SettingsSearchIndex.CategoryRun;
    public bool IsDebugSelected => SelectedCategoryId == SettingsSearchIndex.CategoryDebug;
    public bool IsServicesSelected => SelectedCategoryId == SettingsSearchIndex.CategoryServices;

    // 搜索过滤可见性
    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);
    public bool HasAnySearchMatch { get; private set; } = true;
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

    public void LoadFrom(IdeSettings settings)
    {
        var normalized = settings.Normalize();
        _suppressApply = true;
        try
        {
            SelectedThemeChoice = ThemeChoices.First(c => c.Value == normalized.Appearance.Theme);
            SelectedDensityChoice = DensityChoices.First(c => c.Value == normalized.Appearance.Density);
            UseIslandsLayout = normalized.Appearance.UseIslandsLayout;
            HighContrast = normalized.Appearance.HighContrast;
            EnableWindowTransparency = normalized.Appearance.EnableWindowTransparency;
            SelectedMotionChoice = MotionChoices.First(c => c.Value == normalized.Appearance.Motion);

            EditorFontFamily = normalized.Editor.FontFamily;
            EditorFontSize = normalized.Editor.FontSize;
            EditorTabSize = normalized.Editor.TabSize;
            ConvertTabsToSpaces = normalized.Editor.ConvertTabsToSpaces;
            WordWrap = normalized.Editor.WordWrap;
            ShowLineNumbers = normalized.Editor.ShowLineNumbers;
            ShowWhitespace = normalized.Editor.ShowWhitespace;
            FormatOnSave = normalized.Editor.FormatOnSave;
            CompletionHistory = normalized.Editor.CompletionHistory;
            ParameterHints = normalized.Editor.ParameterHints;
            InferredTypeHints = normalized.Editor.InferredTypeHints;
            CodeLensReferences = normalized.Editor.CodeLensReferences;
            DocumentHighlights = normalized.Editor.DocumentHighlights;
            Folding = normalized.Editor.Folding;
            DocumentLinks = normalized.Editor.DocumentLinks;
            SemanticTokens = normalized.Editor.SemanticTokens;
            DiagnosticsLevel = normalized.Editor.DiagnosticsLevel;
            _diagnosticRules = new Dictionary<string, string>(
                normalized.Editor.DiagnosticRules, StringComparer.OrdinalIgnoreCase);

            DoubleShiftSearchEnabled = normalized.Navigation.DoubleShiftSearchEnabled;
            DoubleShiftWindowMs = normalized.Navigation.DoubleShiftWindowMs;
            _appliedShortcutPreset = normalized.Navigation.ShortcutPreset;
            SelectedShortcutPresetChoice = ShortcutPresetChoices.First(c => c.Value == _appliedShortcutPreset);
            ClearPendingShortcutPresetDiff();

            DefaultExecutionMode = normalized.Run.DefaultExecutionMode;
            DefaultPreprocessorSymbolsText = string.Join(";", normalized.Run.DefaultPreprocessorSymbols);
            AutoSaveBeforeRun = normalized.Run.AutoSaveBeforeRun;
            FocusOutputOnRun = normalized.Run.FocusOutputOnRun;

            DefaultDebugMode = normalized.Debug.DefaultDebugMode;
            StopOnEntry = normalized.Debug.StopOnEntry;
            DefaultRemoteHost = normalized.Debug.DefaultRemoteHost;
            DefaultRemotePort = normalized.Debug.DefaultRemotePort;

            LspTraceEnabled = normalized.Services.LspTraceEnabled;
            ToolCliPath = normalized.Services.CliPath;
            ToolLspPath = normalized.Services.LspPath;
            ToolWorkerPath = normalized.Services.WorkerPath;
            ToolRepositoryRoot = normalized.Services.RepositoryRoot;
        }
        finally
        {
            _suppressApply = false;
        }
    }

    public IdeSettings ToSettings() => new IdeSettings
    {
        Appearance = new AppearanceSettings
        {
            Theme = SelectedThemeChoice?.Value ?? UiThemePreference.System,
            Density = SelectedDensityChoice?.Value ?? UiDensity.Standard,
            UseIslandsLayout = UseIslandsLayout,
            HighContrast = HighContrast,
            EnableWindowTransparency = EnableWindowTransparency,
            Motion = SelectedMotionChoice?.Value ?? UiMotionPreference.System
        },
        Editor = new EditorSettings
        {
            FontFamily = EditorFontFamily,
            FontSize = EditorFontSize,
            TabSize = EditorTabSize,
            ConvertTabsToSpaces = ConvertTabsToSpaces,
            WordWrap = WordWrap,
            ShowLineNumbers = ShowLineNumbers,
            ShowWhitespace = ShowWhitespace,
            FormatOnSave = FormatOnSave,
            CompletionHistory = CompletionHistory,
            ParameterHints = ParameterHints,
            InferredTypeHints = InferredTypeHints,
            CodeLensReferences = CodeLensReferences,
            DocumentHighlights = DocumentHighlights,
            Folding = Folding,
            DocumentLinks = DocumentLinks,
            SemanticTokens = SemanticTokens,
            DiagnosticsLevel = DiagnosticsLevel,
            DiagnosticRules = new Dictionary<string, string>(_diagnosticRules, StringComparer.OrdinalIgnoreCase)
        },
        Navigation = new NavigationSettings
        {
            DoubleShiftSearchEnabled = DoubleShiftSearchEnabled,
            DoubleShiftWindowMs = DoubleShiftWindowMs,
            ShortcutPreset = _appliedShortcutPreset
        },
        Run = new RunSettings
        {
            DefaultExecutionMode = DefaultExecutionMode,
            DefaultPreprocessorSymbols = ParseSymbols(DefaultPreprocessorSymbolsText),
            AutoSaveBeforeRun = AutoSaveBeforeRun,
            FocusOutputOnRun = FocusOutputOnRun
        },
        Debug = new DebugSettings
        {
            DefaultDebugMode = DefaultDebugMode,
            StopOnEntry = StopOnEntry,
            DefaultRemoteHost = DefaultRemoteHost,
            DefaultRemotePort = DefaultRemotePort
        },
        Services = new ServicesSettings
        {
            LspTraceEnabled = LspTraceEnabled,
            CliPath = ToolCliPath,
            LspPath = ToolLspPath,
            WorkerPath = ToolWorkerPath,
            RepositoryRoot = ToolRepositoryRoot
        }
    }.Normalize();

    public void Open(string? categoryId = null)
    {
        StatusMessage = "";
        SearchQuery = "";
        if (!string.IsNullOrWhiteSpace(categoryId) &&
            SettingsSearchIndex.Categories.Any(c => c.Id == categoryId))
        {
            SelectedCategoryId = categoryId;
        }

        // 打开设置时刷新按键速查（含真实可用性与禁用原因、按动作名/按键查找）
        RefreshShortcutReference();
        IsOpen = true;
        Opened?.Invoke();
    }

    [RelayCommand]
    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        Closed?.Invoke();
    }

    [RelayCommand]
    public void SelectCategory(string categoryId)
    {
        if (SettingsSearchIndex.Categories.Any(c => c.Id == categoryId))
        {
            SelectedCategoryId = categoryId;
        }
    }

    [RelayCommand]
    public void ResetCurrentCategory()
    {
        var defaults = IdeSettings.CreateDefault();
        var current = ToSettings();
        switch (SelectedCategoryId)
        {
            case SettingsSearchIndex.CategoryAppearance:
                current.Appearance = defaults.Appearance;
                break;
            case SettingsSearchIndex.CategoryEditor:
                current.Editor = defaults.Editor;
                break;
            case SettingsSearchIndex.CategoryNavigation:
                current.Navigation = defaults.Navigation;
                break;
            case SettingsSearchIndex.CategoryRun:
                current.Run = defaults.Run;
                break;
            case SettingsSearchIndex.CategoryDebug:
                current.Debug = defaults.Debug;
                break;
            case SettingsSearchIndex.CategoryServices:
                current.Services = defaults.Services;
                break;
        }

        LoadFrom(current);
        ApplyCurrentSettings();
        StatusMessage = $"已恢复「{CurrentCategoryTitle}」默认设置";
    }

    [RelayCommand]
    public void ResetAllSettings()
    {
        var defaults = IdeSettings.CreateDefault();
        LoadFrom(defaults);
        ApplyCurrentSettings();
        StatusMessage = "已恢复全部默认设置";
    }

    /// <summary>
    /// 应用待切换的快捷键预设（切换前已在设置页列出将改变用途/新增/移除的键）。
    /// 立即生效、写回用户设置，并刷新快捷键速查表。
    /// </summary>
    [RelayCommand]
    public void ApplyShortcutPreset()
    {
        var target = SelectedShortcutPresetChoice?.Value ?? ShortcutPreset.Old8Lang;
        if (target == _appliedShortcutPreset)
        {
            ClearPendingShortcutPresetDiff();
            return;
        }

        _suppressApply = true;
        try
        {
            _appliedShortcutPreset = target;
        }
        finally
        {
            _suppressApply = false;
        }

        ClearPendingShortcutPresetDiff();
        RefreshShortcutReference();
        ApplyCurrentSettings();
        OnPropertyChanged(nameof(AppliedShortcutPresetDisplay));
        OnPropertyChanged(nameof(ShortcutPresetHintText));
        StatusMessage = $"已应用 {ShortcutBindingTable.GetPresetDisplayName(target)} 快捷键预设并保存";
    }

    [RelayCommand]
    public void CancelShortcutPreset()
    {
        _suppressApply = true;
        try
        {
            SelectedShortcutPresetChoice = ShortcutPresetChoices.First(c => c.Value == _appliedShortcutPreset);
        }
        finally
        {
            _suppressApply = false;
        }

        ClearPendingShortcutPresetDiff();
        StatusMessage = "已取消切换快捷键预设";
    }

    [RelayCommand]
    public void ResetLayout()
    {
        _onResetLayout();
        StatusMessage = "已恢复默认面板布局";
    }

    [RelayCommand]
    public async Task RestartLspAsync()
    {
        await _onRestartLsp();
        StatusMessage = "已触发重启 LSP 语言服务器";
    }

    [RelayCommand]
    public async Task RestartWorkerAsync()
    {
        await _onRestartWorker();
        StatusMessage = "已触发重启 Worker 构建进程";
    }

    public void RefreshWorkspaceIndexStatusText()
    {
        WorkspaceIndexStatusText = _indexStatusProvider?.Invoke() ?? "索引: 未连接";
    }

    [RelayCommand]
    public async Task ContinueWorkspaceIndexAsync()
    {
        if (_onContinueIndex is null)
        {
            return;
        }

        await _onContinueIndex();
        RefreshWorkspaceIndexStatusText();
        StatusMessage = "已请求继续索引工作区";
    }

    [RelayCommand]
    public async Task RebuildWorkspaceIndexAsync()
    {
        if (_onRebuildIndex is null)
        {
            return;
        }

        await _onRebuildIndex();
        RefreshWorkspaceIndexStatusText();
        StatusMessage = "已请求重建工作区索引";
    }

    partial void OnSearchQueryChanged(string value) => RefreshSearchFilter();

    partial void OnSelectedCategoryIdChanged(string value)
    {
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
        OnPropertyChanged(nameof(ShowNavShortcutPreset));
        OnPropertyChanged(nameof(ShowShortcutPresetDiff));
    }

    partial void OnSelectedShortcutPresetChoiceChanged(SettingsChoice<ShortcutPreset> value)
    {
        if (_suppressApply) return;
        var target = value?.Value ?? ShortcutPreset.Old8Lang;
        if (target == _appliedShortcutPreset)
        {
            ClearPendingShortcutPresetDiff();
            return;
        }

        BuildShortcutPresetDiff(target);
    }

    // 即时生效回调
    partial void OnSelectedThemeChoiceChanged(SettingsChoice<UiThemePreference> value) => ApplyCurrentSettings();
    partial void OnSelectedDensityChoiceChanged(SettingsChoice<UiDensity> value) => ApplyCurrentSettings();
    partial void OnUseIslandsLayoutChanged(bool value) => ApplyCurrentSettings();
    partial void OnHighContrastChanged(bool value) => ApplyCurrentSettings();
    partial void OnEnableWindowTransparencyChanged(bool value) => ApplyCurrentSettings();
    partial void OnSelectedMotionChoiceChanged(SettingsChoice<UiMotionPreference> value) => ApplyCurrentSettings();
    partial void OnEditorFontFamilyChanged(string value) => ApplyCurrentSettings();
    partial void OnEditorFontSizeChanged(double value) => ApplyCurrentSettings();
    partial void OnEditorTabSizeChanged(int value) => ApplyCurrentSettings();
    partial void OnConvertTabsToSpacesChanged(bool value) => ApplyCurrentSettings();
    partial void OnWordWrapChanged(bool value) => ApplyCurrentSettings();
    partial void OnShowLineNumbersChanged(bool value) => ApplyCurrentSettings();
    partial void OnShowWhitespaceChanged(bool value) => ApplyCurrentSettings();
    partial void OnFormatOnSaveChanged(bool value) => ApplyCurrentSettings();
    partial void OnCompletionHistoryChanged(bool value) => ApplyCurrentSettings();
    partial void OnParameterHintsChanged(bool value) => ApplyCurrentSettings();
    partial void OnInferredTypeHintsChanged(bool value) => ApplyCurrentSettings();
    partial void OnCodeLensReferencesChanged(bool value) => ApplyCurrentSettings();
    partial void OnDocumentHighlightsChanged(bool value) => ApplyCurrentSettings();
    partial void OnFoldingChanged(bool value) => ApplyCurrentSettings();
    partial void OnDocumentLinksChanged(bool value) => ApplyCurrentSettings();
    partial void OnSemanticTokensChanged(bool value) => ApplyCurrentSettings();
    partial void OnDiagnosticsLevelChanged(string value) => ApplyCurrentSettings();
    partial void OnDoubleShiftSearchEnabledChanged(bool value) => ApplyCurrentSettings();
    partial void OnDoubleShiftWindowMsChanged(int value) => ApplyCurrentSettings();
    partial void OnDefaultExecutionModeChanged(ExecutionMode value) => ApplyCurrentSettings();
    partial void OnDefaultPreprocessorSymbolsTextChanged(string value) => ApplyCurrentSettings();
    partial void OnAutoSaveBeforeRunChanged(bool value) => ApplyCurrentSettings();
    partial void OnFocusOutputOnRunChanged(bool value) => ApplyCurrentSettings();
    partial void OnDefaultDebugModeChanged(ExecutionMode value) => ApplyCurrentSettings();
    partial void OnStopOnEntryChanged(bool value) => ApplyCurrentSettings();
    partial void OnDefaultRemoteHostChanged(string value) => ApplyCurrentSettings();
    partial void OnDefaultRemotePortChanged(int value) => ApplyCurrentSettings();
    partial void OnLspTraceEnabledChanged(bool value) => ApplyCurrentSettings();
    partial void OnToolCliPathChanged(string value) => ApplyCurrentSettings();
    partial void OnToolLspPathChanged(string value) => ApplyCurrentSettings();
    partial void OnToolWorkerPathChanged(string value) => ApplyCurrentSettings();
    partial void OnToolRepositoryRootChanged(string value) => ApplyCurrentSettings();

    private void ApplyCurrentSettings()
    {
        if (_suppressApply) return;
        _onSettingsChanged(ToSettings());
    }

    /// <summary>
    /// 重建快捷键速查表：包含当前预设与平台下的主键/别名/作用域/平台别名/禁用原因，
    /// 未绑定命令也保留（可在命令面板执行），并支持按动作名或按键反查。
    /// </summary>
    public void RefreshShortcutReference()
    {
        _allShortcuts.Clear();
        var table = ShortcutBindingTable.Default;
        var ctx = _contextProvider() with
        {
            ShortcutPreset = _appliedShortcutPreset,
            Platform = _platform,
            IsMacOs = _platform == IdePlatform.MacOs
        };
        var syntheticBound = table.GetBindingsForCommand(
            ShortcutBindingTable.DebugStartOrContinueCommandId, _appliedShortcutPreset, _platform).Count > 0;

        foreach (var command in _commandRegistry.Commands)
        {
            if (syntheticBound &&
                command.Id is IdeCommandRegistry.DebugStart or IdeCommandRegistry.DebugContinue)
            {
                if (command.Id == IdeCommandRegistry.DebugStart)
                {
                    var resolved = ctx.CanDebugContinue ? IdeCommandRegistry.DebugContinue : IdeCommandRegistry.DebugStart;
                    var availability = _commandRegistry.Evaluate(resolved, ctx);
                    var hint = table.GetHint(
                        ShortcutBindingTable.DebugStartOrContinueCommandId, _appliedShortcutPreset, _platform);
                    var displays = table.GetBindingDisplays(
                        ShortcutBindingTable.DebugStartOrContinueCommandId, _appliedShortcutPreset, _platform);
                    var primary = displays.FirstOrDefault(d => d.IsPrimary) ?? displays.FirstOrDefault();
                    _allShortcuts.Add(new ShortcutReferenceItem(
                        "调试",
                        "启动或继续调试（按调试状态选择启动或继续）",
                        string.IsNullOrWhiteSpace(hint) ? "未绑定（可在命令面板执行）" : hint,
                        primary?.ScopeDisplay ?? "全局",
                        table.GetPlatformAliasText(
                            ShortcutBindingTable.DebugStartOrContinueCommandId, _appliedShortcutPreset, _platform),
                        availability.CanExecute ? null : availability.DisabledReason,
                        ShortcutBindingTable.DebugStartOrContinueCommandId,
                        !string.IsNullOrWhiteSpace(hint),
                        primary?.Stage ?? 1));
                }

                continue;
            }

            var displaysForCommand = table.GetBindingDisplays(command.Id, _appliedShortcutPreset, _platform);
            var hintForCommand = table.GetHint(command.Id, _appliedShortcutPreset, _platform);
            var primaryDisplay = displaysForCommand.FirstOrDefault(d => d.IsPrimary) ?? displaysForCommand.FirstOrDefault();
            var bound = !string.IsNullOrWhiteSpace(hintForCommand);
            var availabilityForCommand = _commandRegistry.Evaluate(command.Id, ctx);
            _allShortcuts.Add(new ShortcutReferenceItem(
                command.Category,
                command.Title,
                bound ? hintForCommand! : "未绑定（可在命令面板执行）",
                primaryDisplay?.ScopeDisplay ??
                (table.GetIntendedScope(command.Id) == ShortcutScope.Editor ? "编辑器" : "全局"),
                table.GetPlatformAliasText(command.Id, _appliedShortcutPreset, _platform),
                availabilityForCommand.CanExecute ? null : availabilityForCommand.DisabledReason,
                command.Id,
                bound,
                primaryDisplay?.Stage ?? 0));
        }

        RefreshSearchFilter();
    }

    private void BuildShortcutPresetDiff(ShortcutPreset target)
    {
        var changes = ShortcutBindingTable.Default.DiffPresets(
            _appliedShortcutPreset,
            target,
            _platform,
            id => _commandRegistry.Find(id)?.Title ?? id);
        ShortcutPresetChanges.Clear();
        foreach (var change in changes)
        {
            ShortcutPresetChanges.Add(change);
        }

        OnPropertyChanged(nameof(HasShortcutPresetChanges));
        var targetName = ShortcutBindingTable.GetPresetDisplayName(target);
        if (changes.Count == 0)
        {
            ShortcutPresetDiffSummary = $"切换到 {targetName} 不会改变任何现有按键的用途。";
        }
        else
        {
            var changed = changes.Count(c => c.Kind == ShortcutPresetChangeKind.Changed);
            var added = changes.Count(c => c.Kind == ShortcutPresetChangeKind.Added);
            var removed = changes.Count(c => c.Kind == ShortcutPresetChangeKind.Removed);
            var parts = new List<string>(3);
            if (changed > 0) parts.Add($"改变用途 {changed} 个");
            if (added > 0) parts.Add($"新增 {added} 个");
            if (removed > 0) parts.Add($"移除 {removed} 个");
            ShortcutPresetDiffSummary = $"切换到 {targetName} 将{string.Join("、", parts)}；请确认后应用。";
        }

        HasPendingShortcutPresetChange = true;
        StatusMessage = "请查看按键差异后点击「应用切换」；取消可保持当前预设";
    }

    private void ClearPendingShortcutPresetDiff()
    {
        if (ShortcutPresetChanges.Count > 0)
        {
            ShortcutPresetChanges.Clear();
            OnPropertyChanged(nameof(HasShortcutPresetChanges));
        }

        HasPendingShortcutPresetChange = false;
        ShortcutPresetDiffSummary = "";
        OnPropertyChanged(nameof(ShowNavShortcutPreset));
        OnPropertyChanged(nameof(ShowShortcutPresetDiff));
    }

    private static bool MatchesShortcutItem(ShortcutReferenceItem item, string token)
    {
        static bool Contains(string? text, string value) =>
            !string.IsNullOrEmpty(text) && text.Contains(value, StringComparison.OrdinalIgnoreCase);

        return Contains(item.Title, token) ||
               Contains(item.Shortcut, token) ||
               Contains(item.Category, token) ||
               Contains(item.ScopeDisplay, token) ||
               Contains(item.PlatformAliases, token) ||
               Contains(item.DisabledReason, token) ||
               Contains(item.CommandId, token);
    }

    private void RefreshSearchFilter()
    {
        var query = SearchQuery?.Trim() ?? "";
        var grouped = SettingsSearchIndex.SearchGrouped(query);
        _matchedEntryIds = grouped.SelectMany(g => g.Entries).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);

        var tokens = query.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        FilteredShortcuts.Clear();
        foreach (var item in _allShortcuts)
        {
            if (tokens.Length == 0 || tokens.All(token => MatchesShortcutItem(item, token)))
            {
                FilteredShortcuts.Add(item);
            }
        }

        HasAnySearchMatch = _matchedEntryIds.Count > 0 || (HasSearchQuery && FilteredShortcuts.Count > 0);

        if (HasSearchQuery && HasAnySearchMatch && !HasCategoryMatch(SelectedCategoryId))
        {
            if (grouped.Count > 0)
            {
                SelectedCategoryId = grouped[0].Category.Id;
            }
            else if (FilteredShortcuts.Count > 0)
            {
                SelectedCategoryId = SettingsSearchIndex.CategoryNavigation;
            }
        }

        OnPropertyChanged(nameof(HasSearchQuery));
        OnPropertyChanged(nameof(HasAnySearchMatch));
        OnPropertyChanged(nameof(ShowEmptySearchState));
        OnPropertyChanged(nameof(ShowCategoryAppearance));
        OnPropertyChanged(nameof(ShowCategoryEditor));
        OnPropertyChanged(nameof(ShowCategoryNavigation));
        OnPropertyChanged(nameof(ShowCategoryRun));
        OnPropertyChanged(nameof(ShowCategoryDebug));
        OnPropertyChanged(nameof(ShowCategoryServices));

        OnPropertyChanged(nameof(ShowAppearanceTheme));
        OnPropertyChanged(nameof(ShowAppearanceDensity));
        OnPropertyChanged(nameof(ShowAppearanceIslands));
        OnPropertyChanged(nameof(ShowAppearanceMainCard));
        OnPropertyChanged(nameof(ShowAppearanceHighContrast));
        OnPropertyChanged(nameof(ShowAppearanceTransparency));
        OnPropertyChanged(nameof(ShowAppearanceMotion));
        OnPropertyChanged(nameof(ShowAppearanceResetLayout));
        OnPropertyChanged(nameof(ShowAppearanceA11yCard));

        OnPropertyChanged(nameof(ShowEditorFontFamily));
        OnPropertyChanged(nameof(ShowEditorFontSize));
        OnPropertyChanged(nameof(ShowEditorTabSize));
        OnPropertyChanged(nameof(ShowEditorConvertTabs));
        OnPropertyChanged(nameof(ShowEditorTypographyCard));
        OnPropertyChanged(nameof(ShowEditorWordWrap));
        OnPropertyChanged(nameof(ShowEditorLineNumbers));
        OnPropertyChanged(nameof(ShowEditorWhitespace));
        OnPropertyChanged(nameof(ShowEditorFormatOnSave));
        OnPropertyChanged(nameof(ShowEditorBehaviorCard));

        OnPropertyChanged(nameof(ShowNavDoubleShift));
        OnPropertyChanged(nameof(ShowNavDoubleShiftWindow));
        OnPropertyChanged(nameof(ShowNavDoubleShiftCard));
        OnPropertyChanged(nameof(ShowNavShortcutPreset));
        OnPropertyChanged(nameof(ShowShortcutPresetDiff));
        OnPropertyChanged(nameof(HasShortcutPresetChanges));
        OnPropertyChanged(nameof(AppliedShortcutPresetDisplay));
        OnPropertyChanged(nameof(ShortcutPresetHintText));
        OnPropertyChanged(nameof(ShowNavShortcuts));

        OnPropertyChanged(nameof(ShowRunDefaultMode));
        OnPropertyChanged(nameof(ShowRunPreprocessor));
        OnPropertyChanged(nameof(ShowRunAutoSave));
        OnPropertyChanged(nameof(ShowRunFocusOutput));

        OnPropertyChanged(nameof(ShowDebugDefaultMode));
        OnPropertyChanged(nameof(ShowDebugStopOnEntry));
        OnPropertyChanged(nameof(ShowDebugRemoteAddress));

        OnPropertyChanged(nameof(ShowServicesLspTrace));
        OnPropertyChanged(nameof(ShowServicesActions));
        OnPropertyChanged(nameof(ShowServicesToolPaths));
        OnPropertyChanged(nameof(ShowServicesRepositoryRoot));
        OnPropertyChanged(nameof(ShowServicesToolPathsCard));
    }

    private bool HasCategoryMatch(string categoryId)
    {
        if (categoryId == SettingsSearchIndex.CategoryNavigation && FilteredShortcuts.Count > 0 && HasSearchQuery)
        {
            return true;
        }

        return SettingsSearchIndex.Entries.Any(e => e.CategoryId == categoryId && _matchedEntryIds.Contains(e.Id));
    }

    private bool IsEntryVisible(string entryId) => !HasSearchQuery || _matchedEntryIds.Contains(entryId);

    private static List<string> ParseSymbols(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split([';', ',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.Ordinal)
                .ToList();
}
