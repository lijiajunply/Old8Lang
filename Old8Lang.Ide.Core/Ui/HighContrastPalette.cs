namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// 高对比度语义色板（浅色 / 深色）与 WCAG 2.x 相对亮度对比度计算工具。
/// 包含 JetBrains New UI 全部语义键与 Semi.Avalonia 全局覆写键。
/// 纯数据，供桌面端应用与集成测试共同校验。
/// </summary>
public static class HighContrastPalette
{
    public static IReadOnlyDictionary<string, string> Light { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Surface.Frame"] = "#E2E2EA",
        ["Surface.Window"] = "#FFFFFF",
        ["Surface.Toolbar"] = "#F2F2F5",
        ["Surface.Editor"] = "#FFFFFF",
        ["Surface.EditorGutter"] = "#FFFFFF",
        ["Surface.Panel"] = "#F2F2F5",
        ["Surface.PanelHeader"] = "#F2F2F5",
        ["Surface.Popup"] = "#FFFFFF",
        ["Surface.TabBar"] = "#E6E6EC",
        ["Surface.TabHover"] = "#D6D6E0",
        ["Surface.TabActive"] = "#FFFFFF",
        ["Surface.JumpBar"] = "#FFFFFF",
        ["Surface.Card"] = "#F2F2F5",
        ["Surface.Input"] = "#FFFFFF",
        ["Surface.Capsule"] = "#1A000000",

        ["Text.Primary"] = "#000000",
        ["Text.Secondary"] = "#1F1F24",
        ["Text.Muted"] = "#33333A",
        ["Text.Disabled"] = "#52525C",
        ["Text.OnAccent"] = "#FFFFFF",

        ["Border.Island"] = "#3A3A44",
        ["Border.Default"] = "#3A3A44",
        ["Border.Subtle"] = "#52525E",
        ["Border.Popup"] = "#1F1F24",
        ["Border.Focus"] = "#0044AA",
        ["Border.GlassHighlight"] = "#3A3A44",
        ["Accent"] = "#0044AA",
        ["Accent.Hover"] = "#003380",
        ["Accent.Text"] = "#003A94",
        ["Accent.Soft"] = "#290044AA",
        ["Selection.Active"] = "#B8D6FF",
        ["Selection.Inactive"] = "#DCDCE4",

        ["Control.Hover"] = "#24000000",
        ["Control.Pressed"] = "#38000000",
        ["Control.SegmentedBg"] = "#1C000000",
        ["Control.SegmentedActive"] = "#FFFFFF",
        ["Control.DisabledBackground"] = "#E0E0E8",

        ["Status.Error"] = "#990000",
        ["Status.ErrorSoft"] = "#26990000",
        ["Status.Warning"] = "#6E3F00",
        ["Status.WarningSoft"] = "#266E3F00",
        ["Status.Success"] = "#0F5928",
        ["Status.Info"] = "#0044AA",

        ["Debug.CurrentFrameBg"] = "#FFE082",
        ["Debug.HistoryFrameBg"] = "#BBDEFB",
        ["Debug.BreakpointLineBg"] = "#26990000",
        ["Debug.Logpoint"] = "#6E3F00",
        ["Debug.InlineValueFg"] = "#1F1F24",
        ["Debug.InlineValueBg"] = "#E2E2EA",
        ["Debug.ChangedValueFg"] = "#6E3F00",
        ["Debug.ChangedValueBg"] = "#FFE0B2",

        ["Editor.InlayHintFg"] = "#33333A",
        ["Editor.InlayHintBg"] = "#E6E6EC",
        ["Editor.SymbolHighlightBg"] = "#B8D6FF",

        ["Diff.AddedBg"] = "#C8E6C9",
        ["Diff.AddedWordBg"] = "#A5D6A7",
        ["Diff.RemovedBg"] = "#FFCDD2",
        ["Diff.RemovedWordBg"] = "#EF9A9A",

        ["Profiler.HeatCold"] = "#0044AA",
        ["Profiler.HeatWarm"] = "#6E3F00",
        ["Profiler.HeatHot"] = "#990000",
        ["Profiler.AllocSeries"] = "#4A148C",
        ["Profiler.GcMarker"] = "#6E3F00",

        // Semi.Avalonia 高对比覆写
        ["SemiColorBackground0"] = "#FFFFFF",
        ["SemiColorBackground1"] = "#F2F2F5",
        ["SemiColorBackground2"] = "#E6E6EC",
        ["SemiColorBackground3"] = "#FFFFFF",
        ["SemiColorBackground4"] = "#DCDCE4",
        ["SemiColorBorder"] = "#3A3A44",
        ["SemiColorFocusBorder"] = "#0044AA",
        ["SemiColorText0"] = "#000000",
        ["SemiColorText1"] = "#1F1F24",
        ["SemiColorText2"] = "#33333A",
        ["SemiColorText3"] = "#52525C",
        ["SemiColorPrimary"] = "#0044AA",
        ["SemiColorDanger"] = "#990000",
        ["SemiColorWarning"] = "#6E3F00",
        ["SemiColorSuccess"] = "#0F5928",
        ["SemiColorInfo"] = "#0044AA"
    };

    public static IReadOnlyDictionary<string, string> Dark { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Surface.Frame"] = "#050507",
        ["Surface.Window"] = "#0A0A0D",
        ["Surface.Toolbar"] = "#121217",
        ["Surface.Editor"] = "#000000",
        ["Surface.EditorGutter"] = "#000000",
        ["Surface.Panel"] = "#121217",
        ["Surface.PanelHeader"] = "#121217",
        ["Surface.Popup"] = "#16161D",
        ["Surface.TabBar"] = "#0E0E12",
        ["Surface.TabHover"] = "#24242E",
        ["Surface.TabActive"] = "#16161D",
        ["Surface.JumpBar"] = "#0A0A0D",
        ["Surface.Card"] = "#16161D",
        ["Surface.Input"] = "#000000",
        ["Surface.Capsule"] = "#24FFFFFF",

        ["Text.Primary"] = "#FFFFFF",
        ["Text.Secondary"] = "#E2E2EC",
        ["Text.Muted"] = "#C8C8D4",
        ["Text.Disabled"] = "#9E9EAE",
        ["Text.OnAccent"] = "#000000",

        ["Border.Island"] = "#A8A8BC",
        ["Border.Default"] = "#A8A8BC",
        ["Border.Subtle"] = "#848498",
        ["Border.Popup"] = "#D0D0E0",
        ["Border.Focus"] = "#7DC4FF",
        ["Border.GlassHighlight"] = "#A8A8BC",
        ["Accent"] = "#7DC4FF",
        ["Accent.Hover"] = "#A6D8FF",
        ["Accent.Text"] = "#9AD2FF",
        ["Accent.Soft"] = "#387DC4FF",
        ["Selection.Active"] = "#1A4E8A",
        ["Selection.Inactive"] = "#2C2C38",

        ["Control.Hover"] = "#28FFFFFF",
        ["Control.Pressed"] = "#3CFFFFFF",
        ["Control.SegmentedBg"] = "#22FFFFFF",
        ["Control.SegmentedActive"] = "#2E2E3A",
        ["Control.DisabledBackground"] = "#1E1E26",

        ["Status.Error"] = "#FF9E96",
        ["Status.ErrorSoft"] = "#38FF9E96",
        ["Status.Warning"] = "#FFE082",
        ["Status.WarningSoft"] = "#38FFE082",
        ["Status.Success"] = "#8BE8A8",
        ["Status.Info"] = "#7DC4FF",

        ["Debug.CurrentFrameBg"] = "#4A3C00",
        ["Debug.HistoryFrameBg"] = "#0E3560",
        ["Debug.BreakpointLineBg"] = "#38FF9E96",
        ["Debug.Logpoint"] = "#FFE082",
        ["Debug.InlineValueFg"] = "#E2E2EC",
        ["Debug.InlineValueBg"] = "#24242E",
        ["Debug.ChangedValueFg"] = "#FFE082",
        ["Debug.ChangedValueBg"] = "#4A3C00",

        ["Editor.InlayHintFg"] = "#C8C8D4",
        ["Editor.InlayHintBg"] = "#1E1E26",
        ["Editor.SymbolHighlightBg"] = "#1A4E8A",

        ["Diff.AddedBg"] = "#0D3B1E",
        ["Diff.AddedWordBg"] = "#185C32",
        ["Diff.RemovedBg"] = "#4D1419",
        ["Diff.RemovedWordBg"] = "#7A1F28",

        ["Profiler.HeatCold"] = "#7DC4FF",
        ["Profiler.HeatWarm"] = "#FFE082",
        ["Profiler.HeatHot"] = "#FF9E96",
        ["Profiler.AllocSeries"] = "#D7B4FF",
        ["Profiler.GcMarker"] = "#FFE082",

        // Semi.Avalonia 高对比覆写
        ["SemiColorBackground0"] = "#000000",
        ["SemiColorBackground1"] = "#121217",
        ["SemiColorBackground2"] = "#16161D",
        ["SemiColorBackground3"] = "#16161D",
        ["SemiColorBackground4"] = "#24242E",
        ["SemiColorBorder"] = "#A8A8BC",
        ["SemiColorFocusBorder"] = "#7DC4FF",
        ["SemiColorText0"] = "#FFFFFF",
        ["SemiColorText1"] = "#E2E2EC",
        ["SemiColorText2"] = "#C8C8D4",
        ["SemiColorText3"] = "#9E9EAE",
        ["SemiColorPrimary"] = "#7DC4FF",
        ["SemiColorDanger"] = "#FF9E96",
        ["SemiColorWarning"] = "#FFE082",
        ["SemiColorSuccess"] = "#8BE8A8",
        ["SemiColorInfo"] = "#7DC4FF"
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
