using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeMotionAndAccessibilityTests
{
    [Fact]
    public void MotionRules_MatchDesignSpecAndReducedMotionLimits()
    {
        var normal = MotionRules.GetMetrics(reducedMotion: false);
        Assert.Equal(false, normal.IsReducedMotion);
        Assert.Equal(100, normal.HoverMs);
        Assert.Equal(60, normal.PressedMs);
        Assert.Equal(100, normal.SelectionMs);
        Assert.Equal(120, normal.MenuOpenMs);
        Assert.Equal(80, normal.MenuCloseMs);
        Assert.Equal(180, normal.PanelOpenMs);
        Assert.Equal(140, normal.PanelCloseMs);
        Assert.Equal(0, normal.SplitterMs);
        Assert.Equal(0, normal.CodeJumpMs);
        Assert.Equal(true, normal.AllowPopupTranslation);

        var reduced = MotionRules.GetMetrics(reducedMotion: true);
        Assert.Equal(true, reduced.IsReducedMotion);
        Assert.InRange(reduced.HoverMs, 0, 50);
        Assert.InRange(reduced.PressedMs, 0, 50);
        Assert.InRange(reduced.SelectionMs, 0, 50);
        Assert.Equal(0, reduced.MenuOpenMs);
        Assert.Equal(0, reduced.MenuCloseMs);
        Assert.Equal(0, reduced.PanelOpenMs);
        Assert.Equal(0, reduced.PanelCloseMs);
        Assert.Equal(0, reduced.SplitterMs);
        Assert.Equal(0, reduced.CodeJumpMs);
        Assert.Equal(false, reduced.AllowPopupTranslation);

        Assert.Equal(true, MotionRules.ResolveReducedMotion(UiMotionPreference.System, systemPrefersReducedMotion: true));
        Assert.Equal(false, MotionRules.ResolveReducedMotion(UiMotionPreference.System, systemPrefersReducedMotion: false));
        Assert.Equal(true, MotionRules.ResolveReducedMotion(UiMotionPreference.Reduced, systemPrefersReducedMotion: false));
        Assert.Equal(false, MotionRules.ResolveReducedMotion(UiMotionPreference.Normal, systemPrefersReducedMotion: true));
    }

    [Fact]
    public void Transparency_DegradesToSolidWhenHighContrastReducedMotionOrSystemRequestsIt()
    {
        Assert.Equal(true, MotionRules.ShouldUseTransparency(highContrast: false, reducedMotion: false, systemReduceTransparency: false));
        Assert.Equal(false, MotionRules.ShouldUseTransparency(highContrast: true, reducedMotion: false, systemReduceTransparency: false));
        Assert.Equal(false, MotionRules.ShouldUseTransparency(highContrast: false, reducedMotion: true, systemReduceTransparency: false));
        Assert.Equal(false, MotionRules.ShouldUseTransparency(highContrast: false, reducedMotion: false, systemReduceTransparency: true));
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
                    Assert.Equal(true, ratio >= 7.0);
                }

                foreach (var sk in statusKeys)
                {
                    var ratio = HighContrastPalette.ComputeContrastRatio(palette[sk], bg);
                    Assert.Equal(true, ratio >= 7.0);
                }

                var accentRatio = HighContrastPalette.ComputeContrastRatio(palette["Accent"], bg);
                Assert.Equal(true, accentRatio >= 4.5);

                var borderRatio = HighContrastPalette.ComputeContrastRatio(palette["Border.Default"], bg);
                Assert.Equal(true, borderRatio >= 4.5);
            }

            var onAccent = HighContrastPalette.ComputeContrastRatio(palette["Text.OnAccent"], palette["Accent"]);
            Assert.Equal(true, onAccent >= 7.0);

            Assert.Equal(true, palette.ContainsKey("Surface.Frame"));
            Assert.Equal(true, palette.ContainsKey("Surface.Capsule"));
            Assert.Equal(true, palette.ContainsKey("Border.GlassHighlight"));
            var frameBorderRatio = HighContrastPalette.ComputeContrastRatio(palette["Border.Default"], palette["Surface.Frame"]);
            Assert.Equal(true, frameBorderRatio >= 4.5);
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
        Assert.Equal(true, session.HighContrastEnabled);
        Assert.Equal("reduced", session.MotionPreference);
        Assert.Equal(false, session.DoubleShiftSearchEnabled);

        var loaded = IdeUiPreferences.FromSession(session);
        Assert.Equal(true, loaded.HighContrast);
        Assert.Equal(UiMotionPreference.Reduced, loaded.Motion);
        Assert.Equal(false, loaded.DoubleShiftSearchEnabled);
    }
}
