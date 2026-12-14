using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.Services;

public static class IdeAppearance
{
    public static ThemeVariant ResolveTheme(UiThemePreference preference) => preference switch
    {
        UiThemePreference.Light => ThemeVariant.Light,
        UiThemePreference.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default
    };

    public static void ApplyTheme(Application? application, UiThemePreference preference)
    {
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

    public static void Apply(Application? application, UiThemePreference theme, UiDensity density)
    {
        ApplyTheme(application, theme);
        ApplyDensity(application, density);
    }
}
