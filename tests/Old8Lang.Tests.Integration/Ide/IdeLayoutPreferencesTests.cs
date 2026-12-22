using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeLayoutPreferencesTests
{
    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "old8lang-ide-layout-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void Defaults_RightInspectorHidden_AndLayoutSizesMatchDesign()
    {
        var prefs = new IdeUiPreferences();
        Assert.Equal(UiThemePreference.System, prefs.Theme);
        Assert.Equal(UiDensity.Standard, prefs.Density);
        Assert.True(prefs.IsLeftSidebarVisible);
        Assert.False(prefs.IsRightInspectorVisible);
        Assert.True(prefs.IsBottomDebugAreaVisible);
        Assert.Equal(LayoutRules.DefaultLeftWidth, prefs.LeftPaneWidth);
        Assert.Equal(LayoutRules.DefaultRightWidth, prefs.RightPaneWidth);
        Assert.Equal(LayoutRules.DefaultBottomHeight, prefs.BottomPaneHeight);

        var session = new IdeSessionState();
        Assert.True(session.IsLeftSidebarVisible);
        Assert.False(session.IsRightInspectorVisible);
        Assert.True(session.IsBottomDebugAreaVisible);
    }

    [Fact]
    public void DensityMetrics_MatchStandardAndCompactTable()
    {
        var standard = LayoutRules.GetDensityMetrics(UiDensity.Standard);
        Assert.Equal(40, standard.ToolbarHeight);
        Assert.Equal(36, standard.TabBarHeight);
        Assert.Equal(34, standard.PanelHeaderHeight);
        Assert.Equal(28, standard.ControlMinHeight);
        Assert.Equal(26, standard.RowMinHeight);
        Assert.Equal(38, standard.SidebarEntryWidth);
        Assert.Equal(26, standard.StatusBarMinHeight);
        Assert.Equal(8, standard.PanelPadding);
        Assert.Equal(10, standard.IslandRadius);
        Assert.Equal(6, standard.IslandGap);
        Assert.Equal(38, standard.StripeWidth);
        Assert.Equal(26, standard.JumpBarHeight);

        var compact = LayoutRules.GetDensityMetrics(UiDensity.Compact);
        Assert.Equal(34, compact.ToolbarHeight);
        Assert.Equal(30, compact.TabBarHeight);
        Assert.Equal(28, compact.PanelHeaderHeight);
        Assert.Equal(24, compact.ControlMinHeight);
        Assert.Equal(22, compact.RowMinHeight);
        Assert.Equal(32, compact.SidebarEntryWidth);
        Assert.Equal(22, compact.StatusBarMinHeight);
        Assert.Equal(6, compact.PanelPadding);
        Assert.Equal(8, compact.IslandRadius);
        Assert.Equal(4, compact.IslandGap);
        Assert.Equal(32, compact.StripeWidth);
        Assert.Equal(22, compact.JumpBarHeight);

        var flat = LayoutRules.GetDensityMetrics(UiDensity.Standard, useIslandsLayout: false);
        Assert.Equal(0, flat.IslandRadius);
        Assert.Equal(1, flat.IslandGap);
    }

    [Fact]
    public void PreferenceParsing_FallsBackSafelyAndClampsRanges()
    {
        Assert.Equal(UiThemePreference.System, IdeUiPreferences.ParseTheme(null));
        Assert.Equal(UiThemePreference.System, IdeUiPreferences.ParseTheme("sepia"));
        Assert.Equal(UiThemePreference.Light, IdeUiPreferences.ParseTheme(" LIGHT "));
        Assert.Equal(UiThemePreference.Dark, IdeUiPreferences.ParseTheme("dark"));
        Assert.Equal(UiDensity.Standard, IdeUiPreferences.ParseDensity("spacious"));
        Assert.Equal(UiDensity.Compact, IdeUiPreferences.ParseDensity(" Compact "));

        var session = new IdeSessionState
        {
            ThemePreference = "invalid",
            DensityPreference = "invalid",
            LeftPaneWidth = 9999,
            RightPaneWidth = -5,
            BottomPaneHeight = 1,
            LeftTabIndex = 99,
            RightTabIndex = -3,
            BottomTabIndex = 9
        };
        var prefs = IdeUiPreferences.FromSession(session);
        Assert.Equal(UiThemePreference.System, prefs.Theme);
        Assert.Equal(UiDensity.Standard, prefs.Density);
        Assert.Equal(LayoutRules.MaxLeftWidth, prefs.LeftPaneWidth);
        Assert.Equal(LayoutRules.DefaultRightWidth, prefs.RightPaneWidth);
        Assert.Equal(LayoutRules.MinBottomHeight, prefs.BottomPaneHeight);
        Assert.Equal(3, prefs.LeftTabIndex);
        Assert.Equal(0, prefs.RightTabIndex);
        Assert.Equal(7, prefs.BottomTabIndex);
    }

    [Fact]
    public void WideLayout_DefaultKeepsInspectorHidden_AndOpenedKeepsEditorWidth()
    {
        var hidden = LayoutRules.Compute(1440, 900, new IdeUiPreferences());
        Assert.True(hidden.ShowLeft);
        Assert.False(hidden.ShowRight);
        Assert.False(hidden.RightTemporarilyCollapsed);
        Assert.Equal(250, hidden.LeftWidth);
        Assert.Equal(0, hidden.RightWidth);
        Assert.Equal(220, hidden.BottomHeight);
        Assert.False(hidden.UseToolbarOverflow);

        var opened = LayoutRules.Compute(1440, 900, new IdeUiPreferences { IsRightInspectorVisible = true });
        Assert.True(opened.ShowRight);
        Assert.True(opened.ShowLeft);
        Assert.Equal(250, opened.LeftWidth);
        Assert.Equal(320, opened.RightWidth);
        Assert.False(opened.UseToolbarOverflow);
        // 编辑器可用宽度保持 ≥ 480
        Assert.True(1440 - opened.LeftWidth - opened.RightWidth - LayoutRules.SplitterHit * 2 >= LayoutRules.MinEditorWidth);
    }

    [Fact]
    public void MinimumWindow_ShrinksPanelsAndEnablesToolbarOverflow()
    {
        var prefs = new IdeUiPreferences { IsRightInspectorVisible = true };
        var plan = LayoutRules.Compute(LayoutRules.MinWindowWidth, LayoutRules.MinWindowHeight, prefs);
        Assert.True(plan.ShowLeft);
        Assert.True(plan.ShowRight);
        Assert.False(plan.RightTemporarilyCollapsed);
        Assert.Equal(228, plan.LeftWidth);
        Assert.Equal(240, plan.RightWidth);
        Assert.True(plan.UseToolbarOverflow);
        Assert.True(LayoutRules.MinWindowWidth - plan.LeftWidth - plan.RightWidth - LayoutRules.SplitterHit * 2
                    >= LayoutRules.MinEditorWidth);

        var compact = LayoutRules.Compute(
            LayoutRules.CompactToolbarOverflowWidth - 1,
            LayoutRules.MinWindowHeight,
            new IdeUiPreferences { Density = UiDensity.Compact });
        Assert.True(compact.UseToolbarOverflow);
        var standard = LayoutRules.Compute(
            LayoutRules.CompactToolbarOverflowWidth - 1,
            LayoutRules.MinWindowHeight,
            new IdeUiPreferences { Density = UiDensity.Standard });
        Assert.True(standard.UseToolbarOverflow);
        Assert.False(LayoutRules.Compute(
            LayoutRules.StandardToolbarOverflowWidth + 1,
            900,
            new IdeUiPreferences()).UseToolbarOverflow);
    }

    [Fact]
    public void BottomHeight_ClampsToEditorMinimumAndCanHide()
    {
        var clamped = LayoutRules.Compute(
            960,
            620,
            new IdeUiPreferences { BottomPaneHeight = 500 });
        Assert.Equal(620 - 40 - 26 - 240, clamped.BottomHeight);

        var hidden = LayoutRules.Compute(
            960,
            620,
            new IdeUiPreferences { IsBottomDebugAreaVisible = false });
        Assert.False(hidden.ShowBottom);
        Assert.Equal(0, hidden.BottomHeight);

        var tiny = LayoutRules.Compute(
            960,
            620,
            new IdeUiPreferences { BottomPaneHeight = 10 });
        Assert.Equal(LayoutRules.MinBottomHeight, tiny.BottomHeight);
    }

    [Fact]
    public void NarrowBelowMinimum_TemporarilyCollapsesUnfocusedInspector_AndWideningRestoresOnlyTemporary()
    {
        var userWantsInspector = new IdeUiPreferences { IsRightInspectorVisible = true };
        var narrow = LayoutRules.Compute(900, 620, userWantsInspector);
        Assert.True(narrow.ShowLeft);
        Assert.False(narrow.ShowRight);
        Assert.True(narrow.RightTemporarilyCollapsed);
        Assert.Equal(0, narrow.RightWidth);
        Assert.Equal(250, narrow.LeftWidth);

        // 持久化偏好没有被临时折叠改写
        Assert.True(userWantsInspector.IsRightInspectorVisible);

        var widened = LayoutRules.Compute(960, 620, userWantsInspector);
        Assert.True(widened.ShowRight);
        Assert.False(widened.RightTemporarilyCollapsed);

        // 用户主动收起后，放宽窗口不应自动再打开
        var userHidden = new IdeUiPreferences { IsRightInspectorVisible = false };
        var stillHidden = LayoutRules.Compute(1440, 900, userHidden);
        Assert.False(stillHidden.ShowRight);
        Assert.False(stillHidden.RightTemporarilyCollapsed);
    }

    [Fact]
    public void NarrowWithFocusedInspector_KeepsInspectorVisibleAtMinimumPanelWidths()
    {
        var prefs = new IdeUiPreferences { IsRightInspectorVisible = true };
        var plan = LayoutRules.Compute(900, 620, prefs, rightInspectorFocused: true);
        Assert.True(plan.ShowRight);
        Assert.False(plan.RightTemporarilyCollapsed);
        Assert.Equal(LayoutRules.MinLeftWidth, plan.LeftWidth);
        Assert.Equal(LayoutRules.MinRightWidth, plan.RightWidth);
    }

    [Fact]
    public void SessionFile_RoundTripsUiPreferences_AndLegacySessionMigratesDefaults()
    {
        var dir = CreateTempDirectory();
        try
        {
            var service = new WorkspaceService();
            var state = new IdeSessionState
            {
                ThemePreference = "dark",
                DensityPreference = "compact",
                LeftPaneWidth = 320,
                RightPaneWidth = 360,
                BottomPaneHeight = 260,
                IsLeftSidebarVisible = false,
                IsRightInspectorVisible = true,
                IsBottomDebugAreaVisible = false,
                LeftTabIndex = 2,
                RightTabIndex = 1,
                BottomTabIndex = 3
            };
            service.SaveSessionState(state, dir);

            var loaded = service.LoadSessionState(dir);
            var prefs = IdeUiPreferences.FromSession(loaded);
            Assert.Equal(UiThemePreference.Dark, prefs.Theme);
            Assert.Equal(UiDensity.Compact, prefs.Density);
            Assert.Equal(320, prefs.LeftPaneWidth);
            Assert.Equal(360, prefs.RightPaneWidth);
            Assert.Equal(260, prefs.BottomPaneHeight);
            Assert.False(prefs.IsLeftSidebarVisible);
            Assert.True(prefs.IsRightInspectorVisible);
            Assert.False(prefs.IsBottomDebugAreaVisible);
            Assert.Equal(2, prefs.LeftTabIndex);
            Assert.Equal(1, prefs.RightTabIndex);
            Assert.Equal(3, prefs.BottomTabIndex);

            // 旧版 session.json 不含新外观/可见性字段：右检查器默认隐藏，尺寸仍被夹紧读取
            var legacyJson = """
            {
              "workspaceRoot": "C:\\demo",
              "leftPaneWidth": 240,
              "rightPaneWidth": 360,
              "bottomPaneHeight": 220
            }
            """;
            Directory.CreateDirectory(Path.Combine(dir, ".old8ide"));
            File.WriteAllText(Path.Combine(dir, ".old8ide", "session.json"), legacyJson);
            var legacy = service.LoadSessionState(dir);
            var legacyPrefs = IdeUiPreferences.FromSession(legacy);
            Assert.Equal(UiThemePreference.System, legacyPrefs.Theme);
            Assert.Equal(UiDensity.Standard, legacyPrefs.Density);
            Assert.True(legacyPrefs.IsLeftSidebarVisible);
            Assert.False(legacyPrefs.IsRightInspectorVisible);
            Assert.True(legacyPrefs.IsBottomDebugAreaVisible);
            Assert.Equal(240, legacyPrefs.LeftPaneWidth);
            Assert.Equal(360, legacyPrefs.RightPaneWidth);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void CorruptSessionFile_FallsBackToDefaults_WithoutBlockingProjectOpen()
    {
        var dir = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, ".old8ide"));
            File.WriteAllText(Path.Combine(dir, ".old8ide", "session.json"), "{ not valid json");
            var service = new WorkspaceService();
            var workspace = service.OpenFolderOrProject(dir);
            Assert.NotEqual(WorkspaceKind.None, workspace.Kind);

            var loaded = service.LoadSessionState(dir);
            var prefs = IdeUiPreferences.FromSession(loaded);
            Assert.Equal(UiThemePreference.System, prefs.Theme);
            Assert.Equal(UiDensity.Standard, prefs.Density);
            Assert.Equal(LayoutRules.DefaultLeftWidth, prefs.LeftPaneWidth);
            Assert.Equal(LayoutRules.DefaultRightWidth, prefs.RightPaneWidth);
            Assert.Equal(LayoutRules.DefaultBottomHeight, prefs.BottomPaneHeight);
            Assert.True(prefs.IsLeftSidebarVisible);
            Assert.False(prefs.IsRightInspectorVisible);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ViewModel_TracksUiPreferencesAndResetLayoutRestoresDefaults()
    {
        var vm = new MainViewModel();
        Assert.False(vm.IsRightInspectorVisible);
        vm.ThemePreference = UiThemePreference.Dark;
        vm.DensityPreference = UiDensity.Compact;
        vm.IsLeftSidebarVisible = false;
        vm.IsRightInspectorVisible = true;
        vm.IsBottomDebugAreaVisible = false;
        vm.LeftPaneWidth = 333;
        vm.RightPaneWidth = 400;
        vm.BottomPaneHeight = 260;
        vm.LeftTabIndex = 2;

        var prefs = vm.BuildUiPreferences();
        Assert.Equal(UiThemePreference.Dark, prefs.Theme);
        Assert.Equal(UiDensity.Compact, prefs.Density);
        Assert.Equal(333, prefs.LeftPaneWidth);
        Assert.Equal(400, prefs.RightPaneWidth);
        Assert.Equal(260, prefs.BottomPaneHeight);
        Assert.False(prefs.IsLeftSidebarVisible);
        Assert.True(prefs.IsRightInspectorVisible);
        Assert.False(prefs.IsBottomDebugAreaVisible);

        var resetRaised = false;
        vm.LayoutResetRequested += () => resetRaised = true;
        vm.ResetLayout();
        Assert.True(resetRaised);
        Assert.True(vm.IsLeftSidebarVisible);
        Assert.False(vm.IsRightInspectorVisible);
        Assert.True(vm.IsBottomDebugAreaVisible);
        Assert.Equal(LayoutRules.DefaultLeftWidth, vm.LeftPaneWidth);
        Assert.Equal(LayoutRules.DefaultRightWidth, vm.RightPaneWidth);
        Assert.Equal(LayoutRules.DefaultBottomHeight, vm.BottomPaneHeight);
        Assert.Equal(0, vm.LeftTabIndex);

        vm.ShowProjectSearch();
        Assert.True(vm.IsLeftSidebarVisible);
        Assert.Equal(2, vm.LeftTabIndex);

        vm.DensityPreference = UiDensity.Standard;
        vm.ToggleDensity();
        Assert.Equal(UiDensity.Compact, vm.DensityPreference);

        // Rider 风格 Cmd/Ctrl+1~4 左侧导航单键切/收与归焦编辑器
        var editorFocused = false;
        vm.FocusEditorRequested += () => editorFocused = true;
        vm.ToggleLeftNavTab(1);
        Assert.True(vm.IsLeftSidebarVisible);
        Assert.Equal(1, vm.LeftTabIndex);
        Assert.False(editorFocused);

        // 再次按同一键：收起左侧栏并归焦编辑器
        vm.ToggleLeftNavTab(1);
        Assert.False(vm.IsLeftSidebarVisible);
        Assert.True(editorFocused);

        // 收起状态下按另一键：重新展开并切换到目标页
        vm.ToggleLeftNavTab(3);
        Assert.True(vm.IsLeftSidebarVisible);
        Assert.Equal(3, vm.LeftTabIndex);
    }

    [Fact]
    public void StartupSession_AcceptsValidWorkspaceSessionWithoutWorkspaceRoot()
    {
        var dir = CreateTempDirectory();
        var appDataDir = CreateTempDirectory();
        try
        {
            var service = new WorkspaceService(appDataDir);
            var globalState = new IdeSessionState
            {
                WorkspaceRoot = dir,
                ThemePreference = "dark",
                DensityPreference = "standard",
                LeftPaneWidth = 270
            };
            service.SaveSessionState(globalState, dir, mirrorToAppData: true);
            var mirrored = service.LoadSessionState();

            var workspaceSessionPath = Path.Combine(dir, ".old8ide", "session.json");
            File.WriteAllText(workspaceSessionPath,
                """{"themePreference":"light","densityPreference":"compact","leftPaneWidth":300}""");

            Assert.True(service.TryLoadSessionState(dir, out var loaded));
            Assert.Equal(Path.GetFullPath(dir), loaded.WorkspaceRoot);

            var startup = service.ResolveStartupSession(mirrored);
            var prefs = IdeUiPreferences.FromSession(startup);
            Assert.Equal(Path.GetFullPath(dir), startup.WorkspaceRoot);
            Assert.Equal(UiThemePreference.Light, prefs.Theme);
            Assert.Equal(UiDensity.Compact, prefs.Density);
            Assert.Equal(300, prefs.LeftPaneWidth);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
            Directory.Delete(appDataDir, recursive: true);
        }
    }

    [Fact]
    public void StartupSession_PrefersWorkspaceSession_AndFallsBackWhenWorkspaceSessionCorrupt()
    {
        var dir = CreateTempDirectory();
        var appDataDir = CreateTempDirectory();
        try
        {
            var service = new WorkspaceService(appDataDir);
            var globalState = new IdeSessionState
            {
                WorkspaceRoot = dir,
                ThemePreference = "dark",
                DensityPreference = "standard",
                LeftPaneWidth = 270,
                IsRightInspectorVisible = true
            };
            service.SaveSessionState(globalState, dir, mirrorToAppData: true);
            var mirrored = service.LoadSessionState();
            Assert.Equal(dir, mirrored.WorkspaceRoot);
            Assert.Equal(UiThemePreference.Dark, IdeUiPreferences.FromSession(mirrored).Theme);

            var workspaceState = new IdeSessionState
            {
                WorkspaceRoot = dir,
                ThemePreference = "light",
                DensityPreference = "compact",
                LeftPaneWidth = 310,
                IsRightInspectorVisible = false
            };
            service.SaveSessionState(workspaceState, dir);

            var startup = service.ResolveStartupSession(mirrored);
            var prefs = IdeUiPreferences.FromSession(startup);
            Assert.Equal(UiThemePreference.Light, prefs.Theme);
            Assert.Equal(UiDensity.Compact, prefs.Density);
            Assert.Equal(310, prefs.LeftPaneWidth);
            Assert.False(prefs.IsRightInspectorVisible);

            File.WriteAllText(Path.Combine(dir, ".old8ide", "session.json"), "{ broken");
            var fallback = service.ResolveStartupSession(mirrored);
            Assert.Equal(dir, fallback.WorkspaceRoot);
            Assert.Equal(UiThemePreference.Dark, IdeUiPreferences.FromSession(fallback).Theme);
            Assert.Equal(270, IdeUiPreferences.FromSession(fallback).LeftPaneWidth);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
            Directory.Delete(appDataDir, recursive: true);
        }
    }
}
