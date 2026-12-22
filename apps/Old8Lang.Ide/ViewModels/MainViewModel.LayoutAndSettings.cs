using Avalonia;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Services;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    private readonly GlobalSettingsService _globalSettingsService;
    public bool IsRightIlSelected
    {
        get => RightTabIndex == 2;
        set { if (value) RightTabIndex = 2; }
    }

    public bool IsBottomProblemsSelected
    {
        get => BottomTabIndex == 0;
        set { if (value) BottomTabIndex = 0; }
    }

    public bool IsBottomOutputSelected
    {
        get => BottomTabIndex == 1;
        set { if (value) BottomTabIndex = 1; }
    }

    public bool IsBottomBuildSelected
    {
        get => BottomTabIndex == 2;
        set { if (value) BottomTabIndex = 2; }
    }

    public bool IsBottomProfilerSelected
    {
        get => BottomTabIndex == 3;
        set { if (value) BottomTabIndex = 3; }
    }

    public bool IsBottomTestsSelected
    {
        get => BottomTabIndex == 4;
        set { if (value) BottomTabIndex = 4; }
    }

    public bool IsBottomSessionSelected
    {
        get => BottomTabIndex == 5;
        set { if (value) BottomTabIndex = 5; }
    }

    public bool IsBottomReferencesSelected
    {
        get => BottomTabIndex == 6;
        set { if (value) BottomTabIndex = 6; }
    }

    public bool IsBottomHierarchySelected
    {
        get => BottomTabIndex == 7;
        set { if (value) BottomTabIndex = 7; }
    }

    public bool IsBottomDebugWorkbenchSelected
    {
        get => BottomTabIndex == 8;
        set { if (value) BottomTabIndex = 8; }
    }

    partial void OnThemePreferenceChanged(UiThemePreference value)
    {
        IdeAppearance.ApplyTheme(Application.Current, value);
        if (HighContrastEnabled)
        {
            IdeAppearance.ApplyHighContrast(Application.Current, true);
        }

        SyncPropertyToGlobalSettings();
    }

    partial void OnDensityPreferenceChanged(UiDensity value)
    {
        IdeAppearance.ApplyDensity(Application.Current, value, UseIslandsLayout);
        SyncPropertyToGlobalSettings();
    }

    partial void OnUseIslandsLayoutChanged(bool value)
    {
        IdeAppearance.ApplyDensity(Application.Current, DensityPreference, value);
        SyncPropertyToGlobalSettings();
    }

    partial void OnHighContrastEnabledChanged(bool value)
    {
        IdeAppearance.ApplyHighContrast(Application.Current, value);
        SyncPropertyToGlobalSettings();
    }

    partial void OnMotionPreferenceChanged(UiMotionPreference value)
    {
        IdeAppearance.ApplyMotion(Application.Current, value);
        SyncPropertyToGlobalSettings();
    }

    partial void OnDoubleShiftSearchEnabledChanged(bool value)
    {
        _ = value;
        SyncPropertyToGlobalSettings();
    }
    partial void OnEnableWindowTransparencyChanged(bool value)
    {
        _ = value;
        SyncPropertyToGlobalSettings();
    }

    partial void OnIsRunningChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(IsBusy));
    }
    partial void OnIsBuildingChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(IsBusy));
    }
    partial void OnErrorCountChanged(int value)
    {
        _ = value;
        OnPropertyChanged(nameof(HasErrors));
    }
    partial void OnWarningCountChanged(int value)
    {
        _ = value;
        OnPropertyChanged(nameof(HasWarnings));
    }

    partial void OnLeftTabIndexChanged(int value)
    {
        _ = value;
        OnPropertyChanged(nameof(IsNavFilesSelected));
        OnPropertyChanged(nameof(IsNavOutlineSelected));
        OnPropertyChanged(nameof(IsNavSearchSelected));
        OnPropertyChanged(nameof(IsNavDebugSelected));
    }

    partial void OnRightTabIndexChanged(int value)
    {
        _ = value;
        OnPropertyChanged(nameof(IsRightAstSelected));
        OnPropertyChanged(nameof(IsRightVmSelected));
        OnPropertyChanged(nameof(IsRightIlSelected));
    }

    partial void OnBottomTabIndexChanged(int value)
    {
        _ = value;
        OnPropertyChanged(nameof(IsBottomProblemsSelected));
        OnPropertyChanged(nameof(IsBottomOutputSelected));
        OnPropertyChanged(nameof(IsBottomBuildSelected));
        OnPropertyChanged(nameof(IsBottomProfilerSelected));
        OnPropertyChanged(nameof(IsBottomTestsSelected));
        OnPropertyChanged(nameof(IsBottomSessionSelected));
        OnPropertyChanged(nameof(IsBottomReferencesSelected));
        OnPropertyChanged(nameof(IsBottomHierarchySelected));
        OnPropertyChanged(nameof(IsBottomDebugWorkbenchSelected));
    }

    [RelayCommand]
    public void ToggleLeftSidebar() => IsLeftSidebarVisible = !IsLeftSidebarVisible;

    /// <summary>
    /// Rider 风格左侧导航单键切/收：若已展开且处于目标页则收起并归焦编辑器，否则展开并切到目标页。
    /// </summary>
    public void ToggleLeftNavTab(int tabIndex)
    {
        var clamped = Math.Clamp(tabIndex, 0, 3);
        if (IsLeftSidebarVisible && LeftTabIndex == clamped)
        {
            IsLeftSidebarVisible = false;
            FocusEditorRequested?.Invoke();
            return;
        }

        LeftTabIndex = clamped;
        IsLeftSidebarVisible = true;
    }

    [RelayCommand]
    public void ToggleRightInspector() => IsRightInspectorVisible = !IsRightInspectorVisible;

    [RelayCommand]
    public void ToggleBottomDebugArea() => IsBottomDebugAreaVisible = !IsBottomDebugAreaVisible;

    [RelayCommand]
    public void ShowProblemsPanel()
    {
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 0;
    }

    [RelayCommand]
    public void ShowTestsPanel()
    {
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 4;
    }

    [RelayCommand]
    public void ShowSessionPanel()
    {
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 5;
    }

    [RelayCommand]
    public void ShowDebugWorkbenchPanel()
    {
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 8;
    }

    [RelayCommand]
    public void ShowOutputOrBuildPanel()
    {
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = IsBuilding && !IsRunning ? 2 : 1;
    }

    [RelayCommand]
    public void ShowBuildAndServicesPanel()
    {
        IsBottomDebugAreaVisible = true;
        BottomTabIndex = 2;
    }

    [RelayCommand]
    public void ClearBuildLog() => ExecutionOutput.ClearBuildLog();

    [RelayCommand]
    public void OpenNewProject()
    {
        var suggestedParent = _workspaceService.Current.RootDirectory is { } currentRoot
            ? Path.GetDirectoryName(currentRoot)
            : null;
        NewProject.Open(suggestedParent);
    }

    private async void OnNewProjectCreated(ProjectCreationResult result, bool openAfterCreate)
    {
        RunSessionStatusText = $"已创建项目: {result.ProjectName}";
        if (!openAfterCreate)
        {
            return;
        }

        try
        {
            await OpenFolderAsync(result.ProjectDirectory);
            if (!string.IsNullOrWhiteSpace(result.MainEntryPath) && File.Exists(result.MainEntryPath))
            {
                await OpenFileAsync(result.MainEntryPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
        {
            RunSessionStatusText = $"打开新建项目失败: {ex.Message}";
        }
    }

    public event Action<string?>? OpenSettingsRequested;

    [RelayCommand]
    public void OpenSettings(string? category = null)
    {
        Settings.LoadFrom(CurrentSettings);
        Settings.Open(category);
        OpenSettingsRequested?.Invoke(category);
    }

    /// <summary>设置快捷键 Ctrl+,/Cmd+, 的切换语义：已打开时关闭，否则打开。</summary>
    public void ToggleSettings()
    {
        if (Settings.IsOpen)
        {
            Settings.Close();
        }
        else
        {
            OpenSettings();
        }
    }

    partial void OnShortcutPresetChanged(ShortcutPreset value)
    {
        RefreshShortcutHintProperties();
        if (!_globalSettingsService.IsApplyingGlobalSettings)
        {
            SyncPropertyToGlobalSettings();
        }

        ShortcutPresetChanged?.Invoke(value);
    }

    // ==================== 快捷键提示（由统一绑定表派生） ====================

    public string? GetShortcutHint(string commandId) =>
        CommandRegistry.GetShortcutHint(commandId, BuildCommandContext());

    private string BuildTooltip(string label, string commandId)
    {
        var hint = GetShortcutHint(commandId);
        return string.IsNullOrWhiteSpace(hint) ? label : $"{label} ({hint})";
    }

    public string UnifiedSearchTooltip
    {
        get
        {
            var hint = GetShortcutHint(IdeCommandRegistry.SearchEverywhere);
            return string.IsNullOrWhiteSpace(hint) || string.Equals(hint, "双 Shift", StringComparison.Ordinal)
                ? "统一搜索（文件 / 符号 / 命令，双 Shift）"
                : $"统一搜索（文件 / 符号 / 命令，{hint} 或双 Shift）";
        }
    }

    public string LeftSidebarTooltip => BuildTooltip("显示/隐藏左侧导航栏", IdeCommandRegistry.ViewToggleLeftSidebar);
    public string NewProjectTooltip => BuildTooltip("新建项目...", IdeCommandRegistry.FileNewProject);
    public string RunTooltip => BuildTooltip("运行当前目标", IdeCommandRegistry.RunStart);
    public string StopRunTooltip => BuildTooltip("停止运行", IdeCommandRegistry.RunStop);
    public string BottomAreaTooltip => BuildTooltip("显示/隐藏底部调试区", IdeCommandRegistry.ViewToggleBottomArea);
    public string RightInspectorTooltip => BuildTooltip("显示/隐藏右侧检查器", IdeCommandRegistry.ViewToggleRightInspector);
    public string SettingsTooltip => BuildTooltip("打开设置", IdeCommandRegistry.AppOpenSettings);
    public string BuildMenuHeader => BuildTooltip("纯构建：编译生成 VM/IL 快照", IdeCommandRegistry.BuildStart);
    public string DebugMenuHeader
    {
        get
        {
            var hint = GetShortcutHint(IdeCommandRegistry.DebugStart);
            return string.IsNullOrWhiteSpace(hint) ? "启动调试 (DAP)" : $"启动调试 (DAP, {hint})";
        }
    }

    public void RefreshShortcutHintProperties()
    {
        OnPropertyChanged(nameof(UnifiedSearchTooltip));
        OnPropertyChanged(nameof(LeftSidebarTooltip));
        OnPropertyChanged(nameof(NewProjectTooltip));
        OnPropertyChanged(nameof(RunTooltip));
        OnPropertyChanged(nameof(StopRunTooltip));
        OnPropertyChanged(nameof(BottomAreaTooltip));
        OnPropertyChanged(nameof(RightInspectorTooltip));
        OnPropertyChanged(nameof(SettingsTooltip));
        OnPropertyChanged(nameof(BuildMenuHeader));
        OnPropertyChanged(nameof(DebugMenuHeader));
    }

    public void ApplyGlobalSettings(IdeSettings settings, bool persist = true, bool syncSessionRunFields = false) =>
        _globalSettingsService.ApplyGlobalSettings(settings, persist, syncSessionRunFields);

    private void SyncPropertyToGlobalSettings() =>
        _globalSettingsService.SyncPropertyToGlobalSettings();

    [RelayCommand]
    public void ShowProjectSearch()
    {
        IsLeftSidebarVisible = true;
        LeftTabIndex = 2;
    }

    [RelayCommand]
    public void ToggleDensity() =>
        DensityPreference = DensityPreference == UiDensity.Standard ? UiDensity.Compact : UiDensity.Standard;

    [RelayCommand]
    public void ToggleHighContrast() => HighContrastEnabled = !HighContrastEnabled;

    [RelayCommand]
    public void ToggleReducedMotion() =>
        MotionPreference = MotionPreference == UiMotionPreference.Reduced
            ? UiMotionPreference.Normal
            : UiMotionPreference.Reduced;

    [RelayCommand]
    public void ToggleDoubleShiftSearch()
    {
        DoubleShiftSearchEnabled = !DoubleShiftSearchEnabled;
        StatusBarMessage = DoubleShiftSearchEnabled ? "已启用双 Shift 统一搜索" : "已关闭双 Shift 统一搜索";
    }

    [RelayCommand]
    public void OpenUnifiedSearch() => UnifiedSearch.Open();

    [RelayCommand]
    public void OpenCommandPalette() => UnifiedSearch.Open(UnifiedSearchScope.Commands);

    [RelayCommand]
    public void OpenContextActions() => UnifiedSearch.OpenContextActions();

    [RelayCommand]
    public void ResetLayout()
    {
        IsLeftSidebarVisible = true;
        IsRightInspectorVisible = false;
        IsBottomDebugAreaVisible = true;
        LeftPaneWidth = LayoutRules.DefaultLeftWidth;
        RightPaneWidth = LayoutRules.DefaultRightWidth;
        BottomPaneHeight = LayoutRules.DefaultBottomHeight;
        LeftTabIndex = 0;
        RightTabIndex = 0;
        BottomTabIndex = 0;
        LayoutResetRequested?.Invoke();
    }

    public IdeUiPreferences BuildUiPreferences() => new()
    {
        Theme = ThemePreference,
        Density = DensityPreference,
        HighContrast = HighContrastEnabled,
        Motion = MotionPreference,
        DoubleShiftSearchEnabled = DoubleShiftSearchEnabled,
        LeftPaneWidth = LeftPaneWidth,
        RightPaneWidth = RightPaneWidth,
        BottomPaneHeight = BottomPaneHeight,
        IsLeftSidebarVisible = IsLeftSidebarVisible,
        IsRightInspectorVisible = IsRightInspectorVisible,
        IsBottomDebugAreaVisible = IsBottomDebugAreaVisible,
        LeftTabIndex = LeftTabIndex,
        RightTabIndex = RightTabIndex,
        BottomTabIndex = BottomTabIndex
    };

    public IdeCommandContext BuildCommandContext() => _commandExecutionService.BuildCommandContext();

    public Task<bool> ExecuteCommandAsync(string commandId) =>
        _commandExecutionService.ExecuteCommandAsync(commandId);


    IdeSettings IGlobalSettingsHost.CurrentSettings
    {
        get => CurrentSettings;
        set => CurrentSettings = value;
    }

    bool IGlobalSettingsHost.IsLspRunning => _lspClient.IsRunning;

    void IGlobalSettingsHost.NotifyPropertyChanged(string propertyName) => OnPropertyChanged(propertyName);

    void IGlobalSettingsHost.RaiseSettingsApplied(IdeSettings settings) => SettingsApplied?.Invoke(settings);

    void IGlobalSettingsHost.NotifyEditorDecorationsChanged() => EditorDecorationsChanged?.Invoke();

    Task IGlobalSettingsHost.PushProjectConfigurationAsync() => PushProjectConfigurationAsync();

    Task IGlobalSettingsHost.RefreshDocumentDecorationsAsync() => RefreshDocumentDecorationsAsync();
} 
