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

    public static void ApplyDensity(Application? application, UiDensity density)
    {
        application ??= Application.Current;
        if (application is null) return;

        var metrics = LayoutRules.GetDensityMetrics(density);
        IDictionary<object, object?> resources = application.Resources;
        resources["Density.ToolbarHeight"] = metrics.ToolbarHeight;
        resources["Density.TabBarHeight"] = metrics.TabBarHeight;
        resources["Density.PanelHeaderHeight"] = metrics.PanelHeaderHeight;
        resources["Density.ControlMinHeight"] = metrics.ControlMinHeight;
        resources["Density.RowMinHeight"] = metrics.RowMinHeight;
        resources["Density.SidebarEntryWidth"] = metrics.SidebarEntryWidth;
        resources["Density.StatusBarMinHeight"] = metrics.StatusBarMinHeight;
        resources["Density.PanelPadding"] = new Thickness(metrics.PanelPadding);
    }

    public static MotionMetrics ApplyMotion(Application? application, UiMotionPreference preference)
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

            foreach (var alias in HighContrastPalette.LegacyAliases.Keys)
            {
                resources.Remove(alias);
            }

            return;
        }

        var variant = actualVariant ?? application.ActualThemeVariant;
        var palette = variant == ThemeVariant.Dark ? HighContrastPalette.Dark : HighContrastPalette.Light;
        var brushes = new Dictionary<string, SolidColorBrush>(StringComparer.Ordinal);
        foreach (var (key, hex) in palette)
        {
            var brush = new SolidColorBrush(Color.Parse(hex));
            brushes[key] = brush;
            resources[key] = brush;
        }

        foreach (var (alias, targetKey) in HighContrastPalette.LegacyAliases)
        {
            if (brushes.TryGetValue(targetKey, out var brush))
            {
                resources[alias] = brush;
            }
        }
    }

    public static void ApplyWindowTransparency(Window? window, bool highContrast, UiMotionPreference motionPreference)
    {
        if (window is null) return;
        var reduced = MotionRules.ResolveReducedMotion(motionPreference, SystemAccessibility.ReduceMotion);
        var useTransparency = MotionRules.ShouldUseTransparency(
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
        Window? window = null)
    {
        ApplyTheme(application, theme);
        ApplyDensity(application, density);
        ApplyMotion(application, motion);
        ApplyHighContrast(application, highContrast, window?.ActualThemeVariant ?? application?.ActualThemeVariant);
        ApplyWindowTransparency(window, highContrast, motion);
    }
}
