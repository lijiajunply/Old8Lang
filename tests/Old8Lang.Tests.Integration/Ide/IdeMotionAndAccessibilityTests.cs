using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeMotionAndAccessibilityTests
{
    [Fact]
    public void MotionRules_MatchDesignSpecAndReducedMotionLimits()
    {
        var normal = MotionRules.GetMetrics(reducedMotion: false);
        Assert.False(normal.IsReducedMotion);
        Assert.Equal(100, normal.HoverMs);
        Assert.Equal(60, normal.PressedMs);
        Assert.Equal(100, normal.SelectionMs);
        Assert.Equal(120, normal.MenuOpenMs);
        Assert.Equal(80, normal.MenuCloseMs);
        Assert.Equal(180, normal.PanelOpenMs);
        Assert.Equal(140, normal.PanelCloseMs);
        Assert.Equal(0, normal.SplitterMs);
        Assert.Equal(0, normal.CodeJumpMs);
        Assert.True(normal.AllowPopupTranslation);

        var reduced = MotionRules.GetMetrics(reducedMotion: true);
        Assert.True(reduced.IsReducedMotion);
        Assert.InRange(reduced.HoverMs, 0, 50);
        Assert.InRange(reduced.PressedMs, 0, 50);
        Assert.InRange(reduced.SelectionMs, 0, 50);
        Assert.Equal(0, reduced.MenuOpenMs);
        Assert.Equal(0, reduced.MenuCloseMs);
        Assert.Equal(0, reduced.PanelOpenMs);
        Assert.Equal(0, reduced.PanelCloseMs);
        Assert.Equal(0, reduced.SplitterMs);
        Assert.Equal(0, reduced.CodeJumpMs);
        Assert.False(reduced.AllowPopupTranslation);

        Assert.True(MotionRules.ResolveReducedMotion(UiMotionPreference.System, systemPrefersReducedMotion: true));
        Assert.False(MotionRules.ResolveReducedMotion(UiMotionPreference.System, systemPrefersReducedMotion: false));
        Assert.True(MotionRules.ResolveReducedMotion(UiMotionPreference.Reduced, systemPrefersReducedMotion: false));
        Assert.False(MotionRules.ResolveReducedMotion(UiMotionPreference.Normal, systemPrefersReducedMotion: true));
    }

    [Fact]
    public void Transparency_DegradesToSolidWhenHighContrastReducedMotionOrSystemRequestsIt()
    {
        Assert.True(MotionRules.ShouldUseTransparency(highContrast: false, reducedMotion: false, systemReduceTransparency: false));
        Assert.False(MotionRules.ShouldUseTransparency(highContrast: true, reducedMotion: false, systemReduceTransparency: false));
        Assert.False(MotionRules.ShouldUseTransparency(highContrast: false, reducedMotion: true, systemReduceTransparency: false));
        Assert.False(MotionRules.ShouldUseTransparency(highContrast: false, reducedMotion: false, systemReduceTransparency: true));
    }

    [Fact]
    public void HighContrastPalettes_MeetStrictWcagContrastThresholds()
    {
        string[] surfaces = ["Surface.Window", "Surface.Editor", "Surface.Panel", "Surface.Popup"];
        string[] textKeys = ["Text.Primary", "Text.Secondary", "Text.Muted"];
        string[] statusKeys = ["Status.Error", "Status.Warning", "Status.Success"];

        foreach (var palette in new[] { HighContrastPalette.Light, HighContrastPalette.Dark })
        {
            foreach (var surface in surfaces)
            {
                var bg = palette[surface];
                foreach (var tk in textKeys)
                {
                    var ratio = HighContrastPalette.ComputeContrastRatio(palette[tk], bg);
                    Assert.True(ratio >= 7.0);
                }

                foreach (var sk in statusKeys)
                {
                    var ratio = HighContrastPalette.ComputeContrastRatio(palette[sk], bg);
                    Assert.True(ratio >= 7.0);
                }

                var accentRatio = HighContrastPalette.ComputeContrastRatio(palette["Accent"], bg);
                Assert.True(accentRatio >= 4.5);

                var borderRatio = HighContrastPalette.ComputeContrastRatio(palette["Border.Default"], bg);
                Assert.True(borderRatio >= 4.5);
            }

            var onAccent = HighContrastPalette.ComputeContrastRatio(palette["Text.OnAccent"], palette["Accent"]);
            Assert.True(onAccent >= 7.0);

            Assert.True(palette.ContainsKey("Surface.Frame"));
            Assert.True(palette.ContainsKey("Surface.Capsule"));
            Assert.True(palette.ContainsKey("Border.GlassHighlight"));
            Assert.True(palette.ContainsKey("Border.Island"));
            Assert.True(palette.ContainsKey("Debug.CurrentFrameBg"));
            Assert.True(palette.ContainsKey("Debug.HistoryFrameBg"));
            Assert.True(palette.ContainsKey("Debug.ChangedValueFg"));
            Assert.True(palette.ContainsKey("Diff.AddedBg"));
            Assert.True(palette.ContainsKey("Diff.RemovedBg"));
            Assert.True(palette.ContainsKey("Profiler.HeatHot"));
            Assert.True(palette.ContainsKey("SemiColorBackground0"));
            Assert.True(palette.ContainsKey("SemiColorPrimary"));
            var frameBorderRatio = HighContrastPalette.ComputeContrastRatio(palette["Border.Default"], palette["Surface.Frame"]);
            Assert.True(frameBorderRatio >= 4.5);
        }
    }

    [Fact]
    public void Preferences_RoundTripHighContrastMotionAndDoubleShift()
    {
        var session = new IdeSessionState();
        var prefs = new IdeUiPreferences
        {
            Theme = UiThemePreference.Dark,
            Density = UiDensity.Compact,
            HighContrast = true,
            Motion = UiMotionPreference.Reduced,
            DoubleShiftSearchEnabled = false
        };

        prefs.ApplyToSession(session);
        Assert.True(session.HighContrastEnabled);
        Assert.Equal("reduced", session.MotionPreference);
        Assert.False(session.DoubleShiftSearchEnabled);

        var loaded = IdeUiPreferences.FromSession(session);
        Assert.True(loaded.HighContrast);
        Assert.Equal(UiMotionPreference.Reduced, loaded.Motion);
        Assert.False(loaded.DoubleShiftSearchEnabled);
    }
}
