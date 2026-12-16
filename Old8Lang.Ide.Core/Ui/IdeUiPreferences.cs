namespace Old8Lang.Ide.Core.Ui;

public enum UiThemePreference
{
    System,
    Light,
    Dark
}

public enum UiDensity
{
    Standard,
    Compact
}

public enum UiMotionPreference
{
    System,
    Reduced,
    Normal
}

/// <summary>
/// 桌面 IDE 的外观与布局偏好。纯数据，不含 Avalonia 类型；
/// 负责解析会话里的字符串并以安全默认值夹紧尺寸与页签索引。
/// </summary>
public sealed class IdeUiPreferences
{
    public UiThemePreference Theme { get; set; } = UiThemePreference.System;
    public UiDensity Density { get; set; } = UiDensity.Standard;
    public bool HighContrast { get; set; }
    public UiMotionPreference Motion { get; set; } = UiMotionPreference.System;
    public bool DoubleShiftSearchEnabled { get; set; } = true;
    public double LeftPaneWidth { get; set; } = LayoutRules.DefaultLeftWidth;
    public double RightPaneWidth { get; set; } = LayoutRules.DefaultRightWidth;
    public double BottomPaneHeight { get; set; } = LayoutRules.DefaultBottomHeight;
    public bool IsLeftSidebarVisible { get; set; } = true;
    public bool IsRightInspectorVisible { get; set; }
    public bool IsBottomDebugAreaVisible { get; set; } = true;
    public int LeftTabIndex { get; set; }
    public int RightTabIndex { get; set; }
    public int BottomTabIndex { get; set; }

    public static UiThemePreference ParseTheme(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "light" => UiThemePreference.Light,
        "dark" => UiThemePreference.Dark,
        _ => UiThemePreference.System
    };

    public static string FormatTheme(UiThemePreference value) => value switch
    {
        UiThemePreference.Light => "light",
        UiThemePreference.Dark => "dark",
        _ => "system"
    };

    public static UiDensity ParseDensity(string? value) =>
        string.Equals(value?.Trim(), "compact", StringComparison.OrdinalIgnoreCase)
            ? UiDensity.Compact
            : UiDensity.Standard;

    public static string FormatDensity(UiDensity value) =>
        value == UiDensity.Compact ? "compact" : "standard";

    public static UiMotionPreference ParseMotion(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "reduced" => UiMotionPreference.Reduced,
        "normal" => UiMotionPreference.Normal,
        _ => UiMotionPreference.System
    };

    public static string FormatMotion(UiMotionPreference value) => value switch
    {
        UiMotionPreference.Reduced => "reduced",
        UiMotionPreference.Normal => "normal",
        _ => "system"
    };

    public static IdeUiPreferences FromSession(Workspace.IdeSessionState session)
    {
        var prefs = new IdeUiPreferences
        {
            Theme = ParseTheme(session.ThemePreference),
            Density = ParseDensity(session.DensityPreference),
            HighContrast = session.HighContrastEnabled,
            Motion = ParseMotion(session.MotionPreference),
            DoubleShiftSearchEnabled = session.DoubleShiftSearchEnabled,
            LeftPaneWidth = LayoutRules.ClampLeftWidth(session.LeftPaneWidth),
            RightPaneWidth = LayoutRules.ClampRightWidth(session.RightPaneWidth),
            BottomPaneHeight = LayoutRules.ClampBottomHeight(session.BottomPaneHeight),
            IsLeftSidebarVisible = session.IsLeftSidebarVisible,
            IsRightInspectorVisible = session.IsRightInspectorVisible,
            IsBottomDebugAreaVisible = session.IsBottomDebugAreaVisible,
            LeftTabIndex = Math.Clamp(session.LeftTabIndex, 0, 3),
            RightTabIndex = Math.Clamp(session.RightTabIndex, 0, 2),
            BottomTabIndex = Math.Clamp(session.BottomTabIndex, 0, 7)
        };
        return prefs.Normalize();
    }

    public IdeUiPreferences Normalize() => new()
    {
        Theme = Theme,
        Density = Density,
        HighContrast = HighContrast,
        Motion = Motion,
        DoubleShiftSearchEnabled = DoubleShiftSearchEnabled,
        LeftPaneWidth = LayoutRules.ClampLeftWidth(LeftPaneWidth),
        RightPaneWidth = LayoutRules.ClampRightWidth(RightPaneWidth),
        BottomPaneHeight = LayoutRules.ClampBottomHeight(BottomPaneHeight),
        IsLeftSidebarVisible = IsLeftSidebarVisible,
        IsRightInspectorVisible = IsRightInspectorVisible,
        IsBottomDebugAreaVisible = IsBottomDebugAreaVisible,
        LeftTabIndex = Math.Clamp(LeftTabIndex, 0, 3),
        RightTabIndex = Math.Clamp(RightTabIndex, 0, 2),
        BottomTabIndex = Math.Clamp(BottomTabIndex, 0, 7)
    };

    public void ApplyToSession(Workspace.IdeSessionState session)
    {
        var normalized = Normalize();
        session.ThemePreference = FormatTheme(normalized.Theme);
        session.DensityPreference = FormatDensity(normalized.Density);
        session.HighContrastEnabled = normalized.HighContrast;
        session.MotionPreference = FormatMotion(normalized.Motion);
        session.DoubleShiftSearchEnabled = normalized.DoubleShiftSearchEnabled;
        session.LeftPaneWidth = normalized.LeftPaneWidth;
        session.RightPaneWidth = normalized.RightPaneWidth;
        session.BottomPaneHeight = normalized.BottomPaneHeight;
        session.IsLeftSidebarVisible = normalized.IsLeftSidebarVisible;
        session.IsRightInspectorVisible = normalized.IsRightInspectorVisible;
        session.IsBottomDebugAreaVisible = normalized.IsBottomDebugAreaVisible;
        session.LeftTabIndex = normalized.LeftTabIndex;
        session.RightTabIndex = normalized.RightTabIndex;
        session.BottomTabIndex = normalized.BottomTabIndex;
    }
}
