using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Services;

/// <summary>全局设置应用与属性回写所需的宿主状态和回调。</summary>
public interface IGlobalSettingsHost
{
    IdeSettings CurrentSettings { get; set; }
    UiThemePreference ThemePreference { get; set; }
    UiDensity DensityPreference { get; set; }
    bool UseIslandsLayout { get; set; }
    bool HighContrastEnabled { get; set; }
    bool EnableWindowTransparency { get; set; }
    UiMotionPreference MotionPreference { get; set; }
    bool DoubleShiftSearchEnabled { get; set; }
    int DoubleShiftWindowMs { get; set; }
    ShortcutPreset ShortcutPreset { get; set; }
    bool LspTraceEnabled { get; set; }
    string PreprocessorSymbolsText { get; set; }
    DebugViewModel Debug { get; }
    UnifiedSearchViewModel UnifiedSearch { get; }
    SettingsViewModel Settings { get; }
    bool IsLspRunning { get; }
    void NotifyPropertyChanged(string propertyName);
    void RaiseSettingsApplied(IdeSettings settings);
    void NotifyEditorDecorationsChanged();
    Task PushProjectConfigurationAsync();
    Task RefreshDocumentDecorationsAsync();
}

/// <summary>
/// 全局设置编排：规范化并应用到外观/导航/服务/调试属性与工具路径覆盖，持久化设置文件，
/// 同步回写属性到全局设置并触发设置应用/配置推送/装饰刷新回调。
/// </summary>
public sealed class GlobalSettingsService(
    ToolPathsResolver pathsResolver,
    IdeSettingsStore settingsStore,
    IGlobalSettingsHost host)
{
    public bool IsApplyingGlobalSettings { get; private set; }

    public void ApplyGlobalSettings(IdeSettings settings, bool persist = true, bool syncSessionRunFields = false)
    {
        var normalized = settings.Normalize();
        host.CurrentSettings = normalized;
        IsApplyingGlobalSettings = true;
        try
        {
            host.ThemePreference = normalized.Appearance.Theme;
            host.DensityPreference = normalized.Appearance.Density;
            host.UseIslandsLayout = normalized.Appearance.UseIslandsLayout;
            host.HighContrastEnabled = normalized.Appearance.HighContrast;
            host.EnableWindowTransparency = normalized.Appearance.EnableWindowTransparency;
            host.MotionPreference = normalized.Appearance.Motion;

            host.DoubleShiftSearchEnabled = normalized.Navigation.DoubleShiftSearchEnabled;
            host.DoubleShiftWindowMs = normalized.Navigation.DoubleShiftWindowMs;
            host.ShortcutPreset = normalized.Navigation.ShortcutPreset;

            host.LspTraceEnabled = normalized.Services.LspTraceEnabled;
            pathsResolver.CustomCliPath = string.IsNullOrWhiteSpace(normalized.Services.CliPath) ? null : normalized.Services.CliPath;
            pathsResolver.CustomLspPath = string.IsNullOrWhiteSpace(normalized.Services.LspPath) ? null : normalized.Services.LspPath;
            pathsResolver.CustomWorkerPath = string.IsNullOrWhiteSpace(normalized.Services.WorkerPath) ? null : normalized.Services.WorkerPath;
            pathsResolver.RepositoryRootOverride = string.IsNullOrWhiteSpace(normalized.Services.RepositoryRoot) ? null : normalized.Services.RepositoryRoot;
            host.NotifyPropertyChanged(nameof(MainViewModel.ToolResolutionSummary));
            host.NotifyPropertyChanged(nameof(MainViewModel.ServiceHealthTooltip));

            host.Debug.DebugMode = normalized.Debug.DefaultDebugMode == ExecutionMode.Interpreter ? "interpreter" : "vm";
            host.Debug.StopOnEntry = normalized.Debug.StopOnEntry;
            host.Debug.RemoteHost = normalized.Debug.DefaultRemoteHost;
            host.Debug.RemotePort = normalized.Debug.DefaultRemotePort;

            if (syncSessionRunFields)
            {
                host.PreprocessorSymbolsText = string.Join(";", normalized.Run.DefaultPreprocessorSymbols);
            }
        }
        finally
        {
            IsApplyingGlobalSettings = false;
        }

        if (persist)
        {
            settingsStore.TrySave(normalized);
        }

        host.UnifiedSearch.RefreshShortcutContext();
        host.RaiseSettingsApplied(normalized);
        if (host.IsLspRunning)
        {
            _ = host.PushProjectConfigurationAsync();
            _ = host.RefreshDocumentDecorationsAsync();
        }
        else
        {
            host.NotifyEditorDecorationsChanged();
        }
    }

    public void SyncPropertyToGlobalSettings()
    {
        if (IsApplyingGlobalSettings) return;
        var settings = host.CurrentSettings;
        settings.Appearance.Theme = host.ThemePreference;
        settings.Appearance.Density = host.DensityPreference;
        settings.Appearance.UseIslandsLayout = host.UseIslandsLayout;
        settings.Appearance.HighContrast = host.HighContrastEnabled;
        settings.Appearance.EnableWindowTransparency = host.EnableWindowTransparency;
        settings.Appearance.Motion = host.MotionPreference;
        settings.Navigation.DoubleShiftSearchEnabled = host.DoubleShiftSearchEnabled;
        settings.Navigation.DoubleShiftWindowMs = host.DoubleShiftWindowMs;
        settings.Navigation.ShortcutPreset = host.ShortcutPreset;
        settings.Services.LspTraceEnabled = host.LspTraceEnabled;
        settings = settings.Normalize();
        host.CurrentSettings = settings;
        if (!host.Settings.IsOpen)
        {
            host.Settings.LoadFrom(settings);
        }

        settingsStore.TrySave(settings);
        host.RaiseSettingsApplied(settings);
    }
}
