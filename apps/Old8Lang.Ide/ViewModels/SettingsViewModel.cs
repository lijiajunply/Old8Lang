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
        new(ShortcutPreset.VSCode, "VS Code（默认）");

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
}

