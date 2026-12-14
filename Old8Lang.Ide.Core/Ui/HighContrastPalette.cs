namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// 高对比度语义色板（浅色 / 深色）与 WCAG 2.x 相对亮度对比度计算工具。
/// 纯数据，供桌面端应用与集成测试共同校验。
/// </summary>
public static class HighContrastPalette
{
    public static IReadOnlyDictionary<string, string> Light { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Surface.Frame"] = "#E2E2EA",
        ["Surface.Window"] = "#FFFFFF",
        ["Surface.Editor"] = "#FFFFFF",
        ["Surface.Panel"] = "#F2F2F5",
        ["Surface.Popup"] = "#FFFFFF",
        ["Surface.Toolbar"] = "#F2F2F5",
        ["Surface.TabBar"] = "#E6E6EC",
        ["Surface.TabHover"] = "#D6D6E0",
        ["Surface.JumpBar"] = "#FFFFFF",
        ["Surface.Card"] = "#F2F2F5",
        ["Surface.Capsule"] = "#1A000000",

        ["Text.Primary"] = "#000000",
        ["Text.Secondary"] = "#1F1F24",
        ["Text.Muted"] = "#33333A",
        ["Text.Disabled"] = "#52525C",
        ["Text.OnAccent"] = "#FFFFFF",

        ["Border.Default"] = "#3A3A44",
        ["Border.Subtle"] = "#52525E",
        ["Border.GlassHighlight"] = "#3A3A44",
        ["Accent"] = "#0044AA",
        ["Accent.Soft"] = "#290044AA",
        ["Selection.Active"] = "#B8D6FF",
        ["Selection.Inactive"] = "#DCDCE4",

        ["Control.Hover"] = "#24000000",
        ["Control.Pressed"] = "#38000000",
        ["Control.SegmentedBg"] = "#1C000000",
        ["Control.SegmentedActive"] = "#FFFFFF",
        ["Control.DisabledBackground"] = "#E0E0E8",

        ["Status.Error"] = "#990000",
        ["Status.Warning"] = "#6E3F00",
        ["Status.Success"] = "#0F5928"
    };

    public static IReadOnlyDictionary<string, string> Dark { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Surface.Frame"] = "#050507",
        ["Surface.Window"] = "#0A0A0D",
        ["Surface.Editor"] = "#000000",
        ["Surface.Panel"] = "#121217",
        ["Surface.Popup"] = "#16161D",
        ["Surface.Toolbar"] = "#121217",
        ["Surface.TabBar"] = "#0E0E12",
        ["Surface.TabHover"] = "#24242E",
        ["Surface.JumpBar"] = "#0A0A0D",
        ["Surface.Card"] = "#16161D",
        ["Surface.Capsule"] = "#24FFFFFF",

        ["Text.Primary"] = "#FFFFFF",
        ["Text.Secondary"] = "#E2E2EC",
        ["Text.Muted"] = "#C8C8D4",
        ["Text.Disabled"] = "#9E9EAE",
        ["Text.OnAccent"] = "#000000",

        ["Border.Default"] = "#A8A8BC",
        ["Border.Subtle"] = "#848498",
        ["Border.GlassHighlight"] = "#A8A8BC",
        ["Accent"] = "#7DC4FF",
        ["Accent.Soft"] = "#387DC4FF",
        ["Selection.Active"] = "#1A4E8A",
        ["Selection.Inactive"] = "#2C2C38",

        ["Control.Hover"] = "#28FFFFFF",
        ["Control.Pressed"] = "#3CFFFFFF",
        ["Control.SegmentedBg"] = "#22FFFFFF",
        ["Control.SegmentedActive"] = "#2E2E3A",
        ["Control.DisabledBackground"] = "#1E1E26",

        ["Status.Error"] = "#FF9E96",
        ["Status.Warning"] = "#FFE082",
        ["Status.Success"] = "#8BE8A8"
    };

    /// <summary>兼容旧版 Xcode* 键名到语义键的映射。</summary>
    public static IReadOnlyDictionary<string, string> LegacyAliases { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["XcodeWindowBgBrush"] = "Surface.Window",
        ["XcodeToolbarBrush"] = "Surface.Toolbar",
        ["XcodeSidebarBrush"] = "Surface.Panel",
        ["XcodeInspectorBrush"] = "Surface.Panel",
        ["XcodeDebugAreaBrush"] = "Surface.Panel",
        ["XcodeEditorBgBrush"] = "Surface.Editor",
        ["XcodeEditorFgBrush"] = "Text.Primary",
        ["XcodeEditorLineNumberBrush"] = "Text.Muted",
        ["XcodeTabBarBgBrush"] = "Surface.TabBar",
        ["XcodeTabActiveBgBrush"] = "Surface.Editor",
        ["XcodeTabHoverBgBrush"] = "Surface.TabHover",
        ["XcodeJumpBarBgBrush"] = "Surface.JumpBar",
        ["XcodeActivityPillBrush"] = "Surface.Panel",
        ["XcodeActivityPillBorderBrush"] = "Border.Default",
        ["XcodeCardBgBrush"] = "Surface.Card",
        ["XcodeHairlineBrush"] = "Border.Default",
        ["XcodeSubtleBorderBrush"] = "Border.Subtle",
        ["XcodeControlHoverBrush"] = "Control.Hover",
        ["XcodeControlPressedBrush"] = "Control.Pressed",
        ["XcodeSegmentedBgBrush"] = "Control.SegmentedBg",
        ["XcodeSegmentedActiveBgBrush"] = "Control.SegmentedActive",
        ["XcodePrimaryTextBrush"] = "Text.Primary",
        ["XcodeSecondaryTextBrush"] = "Text.Secondary",
        ["XcodeMutedTextBrush"] = "Text.Muted",
        ["XcodeAccentBrush"] = "Accent",
        ["XcodeAccentSoftBrush"] = "Accent.Soft",
        ["XcodeErrorBrush"] = "Status.Error",
        ["XcodeWarningBrush"] = "Status.Warning",
        ["XcodeSuccessBrush"] = "Status.Success"
    };

    /// <summary>计算两个不透明 #RRGGBB 颜色之间的 WCAG 2.x 对比度比值。</summary>
    public static double ComputeContrastRatio(string hexA, string hexB)
    {
        var l1 = RelativeLuminance(hexA);
        var l2 = RelativeLuminance(hexB);
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(string hex)
    {
        var raw = hex.TrimStart('#');
        if (raw.Length == 8) raw = raw[2..];
        var r = Linearize(Convert.ToInt32(raw[0..2], 16) / 255.0);
        var g = Linearize(Convert.ToInt32(raw[2..4], 16) / 255.0);
        var b = Linearize(Convert.ToInt32(raw[4..6], 16) / 255.0);
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    private static double Linearize(double channel) =>
        channel <= 0.03928 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
}
