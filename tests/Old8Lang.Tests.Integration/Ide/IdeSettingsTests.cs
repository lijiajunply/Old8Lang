using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeSettingsTests
{
    private static string CreateTempSettingsPath()
    {
        var dir = Path.Combine(Path.GetTempPath(), "old8lang-ide-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "settings.json");
    }

    [Fact]
    public void Defaults_AndNormalize_ClampAllOutOfRangeValues()
    {
        var defaults = IdeSettings.CreateDefault();
        Assert.Equal(UiThemePreference.System, defaults.Appearance.Theme);
        Assert.Equal(UiDensity.Standard, defaults.Appearance.Density);
        Assert.True(defaults.Appearance.UseIslandsLayout);
        Assert.False(defaults.Appearance.HighContrast);
        Assert.True(defaults.Appearance.EnableWindowTransparency);
        Assert.Equal(UiMotionPreference.System, defaults.Appearance.Motion);

        Assert.Equal("", defaults.Editor.FontFamily);
        Assert.Equal(13, defaults.Editor.FontSize);
        Assert.Equal(4, defaults.Editor.TabSize);
        Assert.True(defaults.Editor.ConvertTabsToSpaces);
        Assert.False(defaults.Editor.WordWrap);
        Assert.True(defaults.Editor.ShowLineNumbers);
        Assert.False(defaults.Editor.ShowWhitespace);
        Assert.False(defaults.Editor.FormatOnSave);

        Assert.True(defaults.Navigation.DoubleShiftSearchEnabled);
        Assert.Equal(350, defaults.Navigation.DoubleShiftWindowMs);
        Assert.Equal(ExecutionMode.Interpreter, defaults.Run.DefaultExecutionMode);
        Assert.True(defaults.Run.AutoSaveBeforeRun);
        Assert.False(defaults.Run.FocusOutputOnRun);
        Assert.Equal(ExecutionMode.Vm, defaults.Debug.DefaultDebugMode);
        Assert.Equal("127.0.0.1", defaults.Debug.DefaultRemoteHost);
        Assert.Equal(4711, defaults.Debug.DefaultRemotePort);
        Assert.False(defaults.Services.LspTraceEnabled);

        var dirty = new IdeSettings
        {
            Editor = new EditorSettings
            {
                FontFamily = "  JetBrains Mono  ",
                FontSize = 999,
                TabSize = 16
            },
            Navigation = new NavigationSettings
            {
                DoubleShiftWindowMs = 50
            },
            Run = new RunSettings
            {
                DefaultPreprocessorSymbols = [" DEBUG ", "", "DEBUG", "FEATURE_A"]
            },
            Debug = new DebugSettings
            {
                DefaultDebugMode = ExecutionMode.Il,
                DefaultRemoteHost = "   ",
                DefaultRemotePort = 99999
            }
        };

        var normalized = dirty.Normalize();
        Assert.Equal("JetBrains Mono", normalized.Editor.FontFamily);
        Assert.Equal(EditorSettings.MaxFontSize, normalized.Editor.FontSize);
        Assert.Equal(8, normalized.Editor.TabSize);
        Assert.Equal(NavigationSettings.MinDoubleShiftWindowMs, normalized.Navigation.DoubleShiftWindowMs);
        Assert.Equal(["DEBUG", "FEATURE_A"], normalized.Run.DefaultPreprocessorSymbols);
        Assert.Equal(ExecutionMode.Vm, normalized.Debug.DefaultDebugMode);
        Assert.Equal("127.0.0.1", normalized.Debug.DefaultRemoteHost);
        Assert.Equal(4711, normalized.Debug.DefaultRemotePort);

        var tooSmall = new IdeSettings
        {
            Editor = new EditorSettings { FontSize = double.NaN, TabSize = 1 },
            Navigation = new NavigationSettings { DoubleShiftWindowMs = 9999 }
        }.Normalize();
        Assert.Equal(EditorSettings.DefaultFontSize, tooSmall.Editor.FontSize);
        Assert.Equal(2, tooSmall.Editor.TabSize);
        Assert.Equal(NavigationSettings.MaxDoubleShiftWindowMs, tooSmall.Navigation.DoubleShiftWindowMs);
    }

    [Fact]
    public void SettingsStore_RoundTripsAtomically_AndFallsBackOnCorruption()
    {
        var path = CreateTempSettingsPath();
        var dir = Path.GetDirectoryName(path)!;
        try
        {
            var store = new IdeSettingsStore(path);
            var settings = IdeSettings.CreateDefault();
            settings.Appearance.Theme = UiThemePreference.Dark;
            settings.Appearance.Density = UiDensity.Compact;
            settings.Appearance.UseIslandsLayout = false;
            settings.Editor.FontSize = 16;
            settings.Editor.WordWrap = true;
            settings.Editor.FormatOnSave = true;
            settings.Services.LspTraceEnabled = true;

            store.Save(settings);
            Assert.True(File.Exists(path));

            var loaded = store.Load();
            Assert.False(loaded.FellBackDueToCorruption);
            Assert.False(loaded.MigratedFromLegacySession);
            Assert.Equal(UiThemePreference.Dark, loaded.Settings.Appearance.Theme);
            Assert.Equal(UiDensity.Compact, loaded.Settings.Appearance.Density);
            Assert.False(loaded.Settings.Appearance.UseIslandsLayout);
            Assert.Equal(16, loaded.Settings.Editor.FontSize);
            Assert.True(loaded.Settings.Editor.WordWrap);
            Assert.True(loaded.Settings.Editor.FormatOnSave);
            Assert.True(loaded.Settings.Services.LspTraceEnabled);

            File.WriteAllText(path, "{ corrupted json");
            var fallback = store.Load();
            Assert.True(fallback.FellBackDueToCorruption);
            Assert.False(string.IsNullOrWhiteSpace(fallback.WarningMessage));
            Assert.Equal(UiThemePreference.System, fallback.Settings.Appearance.Theme);
            Assert.Equal(13, fallback.Settings.Editor.FontSize);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void SettingsStore_MigratesLegacySessionOnce_WhenGlobalSettingsMissing()
    {
        var path = CreateTempSettingsPath();
        var dir = Path.GetDirectoryName(path)!;
        try
        {
            var store = new IdeSettingsStore(path);
            var legacySession = new IdeSessionState
            {
                ThemePreference = "dark",
                DensityPreference = "compact",
                HighContrastEnabled = true,
                MotionPreference = "reduced",
                DoubleShiftSearchEnabled = false
            };

            var firstLoad = store.Load(legacySession);
            Assert.True(firstLoad.MigratedFromLegacySession);
            Assert.False(firstLoad.FellBackDueToCorruption);
            Assert.Equal(UiThemePreference.Dark, firstLoad.Settings.Appearance.Theme);
            Assert.Equal(UiDensity.Compact, firstLoad.Settings.Appearance.Density);
            Assert.True(firstLoad.Settings.Appearance.HighContrast);
            Assert.Equal(UiMotionPreference.Reduced, firstLoad.Settings.Appearance.Motion);
            Assert.False(firstLoad.Settings.Navigation.DoubleShiftSearchEnabled);
            Assert.True(File.Exists(path));

            // 第二次加载直接读 settings.json，不再重复迁移旧会话
            var secondLoad = store.Load(new IdeSessionState { ThemePreference = "light" });
            Assert.False(secondLoad.MigratedFromLegacySession);
            Assert.Equal(UiThemePreference.Dark, secondLoad.Settings.Appearance.Theme);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_AppliesAndPersistsGlobalSettingsImmediately()
    {
        var path = CreateTempSettingsPath();
        var dir = Path.GetDirectoryName(path)!;
        try
        {
            var store = new IdeSettingsStore(path);
            var vm = new MainViewModel(store);

            IdeSettings? appliedSnapshot = null;
            vm.SettingsApplied += s => appliedSnapshot = s;

            vm.OpenSettings(SettingsSearchIndex.CategoryEditor);
            Assert.True(vm.Settings.IsOpen);
            Assert.Equal(SettingsSearchIndex.CategoryEditor, vm.Settings.SelectedCategoryId);

            vm.Settings.EditorFontSize = 15;
            vm.Settings.WordWrap = true;
            vm.Settings.ShowWhitespace = true;

            Assert.NotNull(appliedSnapshot);
            Assert.Equal(15, appliedSnapshot!.Editor.FontSize);
            Assert.True(appliedSnapshot.Editor.WordWrap);
            Assert.True(appliedSnapshot.Editor.ShowWhitespace);

            var persisted = store.Load().Settings;
            Assert.Equal(15, persisted.Editor.FontSize);
            Assert.True(persisted.Editor.WordWrap);
            Assert.True(persisted.Editor.ShowWhitespace);

            vm.Settings.Close();
            Assert.False(vm.Settings.IsOpen);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
