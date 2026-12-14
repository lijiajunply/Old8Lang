using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

public sealed record ShortcutReferenceItem(
    string Category,
    string Title,
    string Shortcut);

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
    private readonly List<ShortcutReferenceItem> _allShortcuts = [];
    private HashSet<string> _matchedEntryIds = new(StringComparer.Ordinal);
    private bool _suppressApply;

    public SettingsViewModel(
        IdeCommandRegistry commandRegistry,
        string settingsFilePath,
        Action<IdeSettings> onSettingsChanged,
        Action onResetLayout,
        Func<Task> onRestartLsp,
        Func<Task> onRestartWorker)
    {
        _commandRegistry = commandRegistry;
        SettingsFilePath = settingsFilePath;
        _onSettingsChanged = onSettingsChanged;
        _onResetLayout = onResetLayout;
        _onRestartLsp = onRestartLsp;
        _onRestartWorker = onRestartWorker;

        var isMac = OperatingSystem.IsMacOS();
        foreach (var cmd in _commandRegistry.Commands)
        {
            var hint = cmd.GetShortcutHint(isMac);
            if (!string.IsNullOrWhiteSpace(hint))
            {
                _allShortcuts.Add(new ShortcutReferenceItem(cmd.Category, cmd.Title, hint));
            }
        }

        // 补充 Rider 风格左侧导航快捷切换提示
        var mod = isMac ? "Cmd" : "Ctrl";
        _allShortcuts.Add(new ShortcutReferenceItem("导航", "切换/收起项目文件栏", $"{mod}+1"));
        _allShortcuts.Add(new ShortcutReferenceItem("导航", "切换/收起文档大纲栏", $"{mod}+2"));
        _allShortcuts.Add(new ShortcutReferenceItem("导航", "切换/收起项目搜索栏", $"{mod}+3"));
        _allShortcuts.Add(new ShortcutReferenceItem("导航", "切换/收起调试导航栏", $"{mod}+4"));

        RefreshSearchFilter();
    }

    public event Action? Opened;
    public event Action? Closed;

    public string SettingsFilePath { get; }

    public ObservableCollection<ShortcutReferenceItem> FilteredShortcuts { get; } = [];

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

    // 导航与快捷键
    [ObservableProperty]
    private bool _doubleShiftSearchEnabled = true;

    [ObservableProperty]
    private int _doubleShiftWindowMs = NavigationSettings.DefaultDoubleShiftWindowMs;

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

    public bool ShowNavDoubleShift => IsEntryVisible("navigation.doubleShiftEnabled");
    public bool ShowNavDoubleShiftWindow => IsEntryVisible("navigation.doubleShiftWindowMs");
    public bool ShowNavDoubleShiftCard => ShowNavDoubleShift || ShowNavDoubleShiftWindow;
    public bool ShowNavShortcuts => IsEntryVisible("navigation.shortcuts") || FilteredShortcuts.Count > 0;

    public bool ShowRunDefaultMode => IsEntryVisible("run.defaultMode");
    public bool ShowRunPreprocessor => IsEntryVisible("run.preprocessorSymbols");
    public bool ShowRunAutoSave => IsEntryVisible("run.autoSaveBeforeRun");
    public bool ShowRunFocusOutput => IsEntryVisible("run.focusOutputOnRun");

    public bool ShowDebugDefaultMode => IsEntryVisible("debug.defaultMode");
    public bool ShowDebugStopOnEntry => IsEntryVisible("debug.stopOnEntry");
    public bool ShowDebugRemoteAddress => IsEntryVisible("debug.remoteAddress");

    public bool ShowServicesLspTrace => IsEntryVisible("services.lspTrace");
    public bool ShowServicesActions => IsEntryVisible("services.actions");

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

            DoubleShiftSearchEnabled = normalized.Navigation.DoubleShiftSearchEnabled;
            DoubleShiftWindowMs = normalized.Navigation.DoubleShiftWindowMs;

            DefaultExecutionMode = normalized.Run.DefaultExecutionMode;
            DefaultPreprocessorSymbolsText = string.Join(";", normalized.Run.DefaultPreprocessorSymbols);
            AutoSaveBeforeRun = normalized.Run.AutoSaveBeforeRun;
            FocusOutputOnRun = normalized.Run.FocusOutputOnRun;

            DefaultDebugMode = normalized.Debug.DefaultDebugMode;
            StopOnEntry = normalized.Debug.StopOnEntry;
            DefaultRemoteHost = normalized.Debug.DefaultRemoteHost;
            DefaultRemotePort = normalized.Debug.DefaultRemotePort;

            LspTraceEnabled = normalized.Services.LspTraceEnabled;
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
            FormatOnSave = FormatOnSave
        },
        Navigation = new NavigationSettings
        {
            DoubleShiftSearchEnabled = DoubleShiftSearchEnabled,
            DoubleShiftWindowMs = DoubleShiftWindowMs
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
            LspTraceEnabled = LspTraceEnabled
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

    private void ApplyCurrentSettings()
    {
        if (_suppressApply) return;
        _onSettingsChanged(ToSettings());
    }

    private void RefreshSearchFilter()
    {
        var query = SearchQuery?.Trim() ?? "";
        var grouped = SettingsSearchIndex.SearchGrouped(query);
        _matchedEntryIds = grouped.SelectMany(g => g.Entries).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);

        FilteredShortcuts.Clear();
        foreach (var item in _allShortcuts)
        {
            if (string.IsNullOrEmpty(query) ||
                item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Shortcut.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Category.Contains(query, StringComparison.OrdinalIgnoreCase))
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
