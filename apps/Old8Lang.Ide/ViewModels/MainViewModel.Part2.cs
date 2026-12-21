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

    partial void OnDoubleShiftSearchEnabledChanged(bool value) => SyncPropertyToGlobalSettings();
    partial void OnEnableWindowTransparencyChanged(bool value) => SyncPropertyToGlobalSettings();

    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(IsBusy));
    partial void OnIsBuildingChanged(bool value) => OnPropertyChanged(nameof(IsBusy));
    partial void OnErrorCountChanged(int value) => OnPropertyChanged(nameof(HasErrors));
    partial void OnWarningCountChanged(int value) => OnPropertyChanged(nameof(HasWarnings));

    partial void OnLeftTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsNavFilesSelected));
        OnPropertyChanged(nameof(IsNavOutlineSelected));
        OnPropertyChanged(nameof(IsNavSearchSelected));
        OnPropertyChanged(nameof(IsNavDebugSelected));
    }

    partial void OnRightTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsRightAstSelected));
        OnPropertyChanged(nameof(IsRightVmSelected));
        OnPropertyChanged(nameof(IsRightIlSelected));
    }

    partial void OnBottomTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsBottomProblemsSelected));
        OnPropertyChanged(nameof(IsBottomOutputSelected));
        OnPropertyChanged(nameof(IsBottomBuildSelected));
        OnPropertyChanged(nameof(IsBottomProfilerSelected));
        OnPropertyChanged(nameof(IsBottomTestsSelected));
        OnPropertyChanged(nameof(IsBottomSessionSelected));
        OnPropertyChanged(nameof(IsBottomReferencesSelected));
        OnPropertyChanged(nameof(IsBottomHierarchySelected));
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
    public void ClearBuildLog() => BuildLogText = "";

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
        catch (Exception ex)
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
        if (!_isApplyingGlobalSettings)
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

    public void ApplyGlobalSettings(IdeSettings settings, bool persist = true, bool syncSessionRunFields = false)
    {
        var normalized = settings.Normalize();
        CurrentSettings = normalized;
        _isApplyingGlobalSettings = true;
        try
        {
            ThemePreference = normalized.Appearance.Theme;
            DensityPreference = normalized.Appearance.Density;
            UseIslandsLayout = normalized.Appearance.UseIslandsLayout;
            HighContrastEnabled = normalized.Appearance.HighContrast;
            EnableWindowTransparency = normalized.Appearance.EnableWindowTransparency;
            MotionPreference = normalized.Appearance.Motion;

            DoubleShiftSearchEnabled = normalized.Navigation.DoubleShiftSearchEnabled;
            DoubleShiftWindowMs = normalized.Navigation.DoubleShiftWindowMs;
            ShortcutPreset = normalized.Navigation.ShortcutPreset;

            LspTraceEnabled = normalized.Services.LspTraceEnabled;
            _pathsResolver.CustomCliPath = string.IsNullOrWhiteSpace(normalized.Services.CliPath) ? null : normalized.Services.CliPath;
            _pathsResolver.CustomLspPath = string.IsNullOrWhiteSpace(normalized.Services.LspPath) ? null : normalized.Services.LspPath;
            _pathsResolver.CustomWorkerPath = string.IsNullOrWhiteSpace(normalized.Services.WorkerPath) ? null : normalized.Services.WorkerPath;
            _pathsResolver.RepositoryRootOverride = string.IsNullOrWhiteSpace(normalized.Services.RepositoryRoot) ? null : normalized.Services.RepositoryRoot;
            OnPropertyChanged(nameof(ToolResolutionSummary));
            OnPropertyChanged(nameof(ServiceHealthTooltip));

            Debug.DebugMode = normalized.Debug.DefaultDebugMode == ExecutionMode.Interpreter ? "interpreter" : "vm";
            Debug.StopOnEntry = normalized.Debug.StopOnEntry;
            Debug.RemoteHost = normalized.Debug.DefaultRemoteHost;
            Debug.RemotePort = normalized.Debug.DefaultRemotePort;

            if (syncSessionRunFields)
            {
                PreprocessorSymbolsText = string.Join(";", normalized.Run.DefaultPreprocessorSymbols);
            }
        }
        finally
        {
            _isApplyingGlobalSettings = false;
        }

        if (persist)
        {
            _settingsStore.TrySave(normalized);
        }

        UnifiedSearch.RefreshShortcutContext();
        SettingsApplied?.Invoke(normalized);
        if (_lspClient.IsRunning)
        {
            _ = PushProjectConfigurationAsync();
            _ = RefreshDocumentDecorationsAsync();
        }
        else
        {
            EditorDecorationsChanged?.Invoke();
        }
    }

    private void SyncPropertyToGlobalSettings()
    {
        if (_isApplyingGlobalSettings) return;
        CurrentSettings.Appearance.Theme = ThemePreference;
        CurrentSettings.Appearance.Density = DensityPreference;
        CurrentSettings.Appearance.UseIslandsLayout = UseIslandsLayout;
        CurrentSettings.Appearance.HighContrast = HighContrastEnabled;
        CurrentSettings.Appearance.EnableWindowTransparency = EnableWindowTransparency;
        CurrentSettings.Appearance.Motion = MotionPreference;
        CurrentSettings.Navigation.DoubleShiftSearchEnabled = DoubleShiftSearchEnabled;
        CurrentSettings.Navigation.DoubleShiftWindowMs = DoubleShiftWindowMs;
        CurrentSettings.Navigation.ShortcutPreset = ShortcutPreset;
        CurrentSettings.Services.LspTraceEnabled = LspTraceEnabled;
        CurrentSettings = CurrentSettings.Normalize();
        if (!Settings.IsOpen)
        {
            Settings.LoadFrom(CurrentSettings);
        }

        _settingsStore.TrySave(CurrentSettings);
        SettingsApplied?.Invoke(CurrentSettings);
    }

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
    public void OpenUnifiedSearch() => UnifiedSearch.Open(UnifiedSearchScope.All);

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

    public IdeCommandContext BuildCommandContext() => new()
    {
        HasActiveDocument = ActiveTab is not null,
        ActiveDocumentIsOld8 = ActiveTab is { IsOld8File: true },
        ActiveDocumentIsReadOnly = ActiveTab is { IsReadOnly: true },
        ActiveDocumentIsFormAvailable = ActiveTab is { IsFormAvailable: true },
        ActiveDocumentIsProjectConfig = ActiveTab is { IsProjectConfig: true },
        ActiveDocumentIsFormMode = ActiveTab is { IsFormMode: true },
        HasWorkspace = _workspaceService.Current.Kind != WorkspaceKind.None,
        IsProjectWorkspace = _workspaceService.Current.Kind == WorkspaceKind.Project,
        IsLspRunning = IsLspRequestAvailable,
        IsRunning = IsRunning,
        IsBuilding = IsBuilding,
        IsDebugging = Debug.IsDebugging,
        IsDebugPaused = Debug.IsPaused,
        CanDebugContinue = Debug.IsDebugging && Debug.IsPaused,
        IsIlMode = SelectedMode == ExecutionMode.Il,
        HasLastScript = HasLastScript,
        HasUnsavedDocuments = OpenTabs.Any(t => t.IsDirty && !t.IsReadOnly),
        HasLocatableProblems = Problems.Any(p => !string.IsNullOrWhiteSpace(p.FilePath) && p.Line > 0),
        ShortcutPreset = ShortcutPreset,
        Platform = ShortcutFormatting.DetectCurrentPlatform(),
        IsMacOs = OperatingSystem.IsMacOS()
    };

    public async Task<bool> ExecuteCommandAsync(string commandId)
    {
        var context = BuildCommandContext();
        var (executed, reason) = await CommandRegistry.ExecuteAsync(commandId, context);
        if (executed)
        {
            RecordRecentCommand(commandId);
            return true;
        }

        var decoratedReason = DecorateDisabledReason(reason);
        if (!string.IsNullOrWhiteSpace(decoratedReason))
        {
            StatusBarMessage = decoratedReason;
        }

        return false;
    }

} 
