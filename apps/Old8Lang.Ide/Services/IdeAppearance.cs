using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.Services;

public static class IdeAppearance
{
    private static readonly Lazy<SystemAccessibilityState> CachedSystemA11y = new(SystemAccessibilityProbe.Probe);

    public static SystemAccessibilityState SystemAccessibility => CachedSystemA11y.Value;

    public static ThemeVariant ResolveTheme(UiThemePreference preference) => preference switch
    {
        UiThemePreference.Light => ThemeVariant.Light,
        UiThemePreference.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default
    };

    public static void ApplyTheme(Application? application, UiThemePreference preference)
    {
        application ??= Application.Current;
        if (application is null) return;
        application.RequestedThemeVariant = ResolveTheme(preference);
    }

    public static void ApplyDensity(Application? application, UiDensity density, bool useIslandsLayout = true)
    {
        application ??= Application.Current;
        if (application is null) return;

        var metrics = LayoutRules.GetDensityMetrics(density, useIslandsLayout);
        IDictionary<object, object?> resources = application.Resources;
        resources["Density.ToolbarHeight"] = metrics.ToolbarHeight;
        resources["Density.StripeWidth"] = metrics.StripeWidth;
        resources["Density.TabBarHeight"] = metrics.TabBarHeight;
        resources["Density.JumpBarHeight"] = metrics.JumpBarHeight;
        resources["Density.PanelHeaderHeight"] = metrics.PanelHeaderHeight;
        resources["Density.ControlMinHeight"] = metrics.ControlMinHeight;
        resources["Density.RowMinHeight"] = metrics.RowMinHeight;
        resources["Density.SidebarEntryWidth"] = metrics.SidebarEntryWidth;
        resources["Density.StatusBarMinHeight"] = metrics.StatusBarMinHeight;
        resources["Density.PanelPadding"] = new Thickness(metrics.PanelPadding);
        resources["Density.IslandRadius"] = new CornerRadius(metrics.IslandRadius);
        resources["Density.IslandGap"] = metrics.IslandGap;
        resources["Density.WorkspacePadding"] = new Thickness(useIslandsLayout ? metrics.IslandGap : 0);
    }

    public static MotionMetrics ApplyMotion(Application? application, UiMotionPreference preference, Window? window = null)
    {
        var reduced = MotionRules.ResolveReducedMotion(preference, SystemAccessibility.ReduceMotion);
        var metrics = MotionRules.GetMetrics(reduced);

        application ??= Application.Current;
        if (application is not null)
        {
            IDictionary<object, object?> resources = application.Resources;
            resources["Motion.HoverDuration"] = metrics.HoverDuration;
            resources["Motion.PressedDuration"] = metrics.PressedDuration;
            resources["Motion.SelectionDuration"] = metrics.SelectionDuration;
            resources["Motion.MenuOpenDuration"] = metrics.MenuOpenDuration;
            resources["Motion.MenuCloseDuration"] = metrics.MenuCloseDuration;
            resources["Motion.PanelOpenDuration"] = metrics.PanelOpenDuration;
            resources["Motion.PanelCloseDuration"] = metrics.PanelCloseDuration;
            resources["Motion.OverlayOpenDuration"] = reduced ? TimeSpan.Zero : TimeSpan.FromMilliseconds(140);
            resources["Motion.OverlayCloseDuration"] = reduced ? TimeSpan.Zero : TimeSpan.FromMilliseconds(90);
        }

        if (window is not null)
        {
            if (reduced)
            {
                window.Classes.Add("reduced-motion");
            }
            else
            {
                window.Classes.Remove("reduced-motion");
            }
        }

        return metrics;
    }

    public static void ApplyHighContrast(Application? application, bool enabled, ThemeVariant? actualVariant = null)
    {
        application ??= Application.Current;
        if (application is null) return;

        IDictionary<object, object?> resources = application.Resources;
        if (!enabled)
        {
            foreach (var key in HighContrastPalette.Light.Keys)
            {
                resources.Remove(key);
            }

            return;
        }

        var variant = actualVariant ?? application.ActualThemeVariant;
        var palette = variant == ThemeVariant.Dark ? HighContrastPalette.Dark : HighContrastPalette.Light;
        foreach (var (key, hex) in palette)
        {
            resources[key] = new SolidColorBrush(Color.Parse(hex));
        }
    }

    public static void ApplyWindowTransparency(
        Window? window,
        bool highContrast,
        UiMotionPreference motionPreference,
        bool enableWindowTransparency = false)
    {
        if (window is null) return;
        var reduced = MotionRules.ResolveReducedMotion(motionPreference, SystemAccessibility.ReduceMotion);
        var useTransparency = enableWindowTransparency && MotionRules.ShouldUseTransparency(
            highContrast,
            reduced,
            SystemAccessibility.ReduceTransparency);
        window.TransparencyLevelHint = useTransparency
            ? [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.None]
            : [WindowTransparencyLevel.None];
    }

    public static void Apply(
        Application? application,
        UiThemePreference theme,
        UiDensity density,
        bool highContrast = false,
        UiMotionPreference motion = UiMotionPreference.System,
        Window? window = null,
        bool useIslandsLayout = true,
        bool enableWindowTransparency = false)
    {
        ApplyTheme(application, theme);
        ApplyDensity(application, density, useIslandsLayout);
        ApplyMotion(application, motion, window);
        ApplyHighContrast(application, highContrast, window?.ActualThemeVariant ?? application?.ActualThemeVariant);
        ApplyWindowTransparency(window, highContrast, motion, enableWindowTransparency);
    }
}
