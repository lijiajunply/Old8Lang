namespace Old8Lang.Ide.Core.Ui;

/// <summary>标准 / 紧凑两档密度的尺寸令牌（单位 DIP，JetBrains New UI）。</summary>
public sealed record DensityMetrics(
    double ToolbarHeight,
    double TabBarHeight,
    double PanelHeaderHeight,
    double ControlMinHeight,
    double RowMinHeight,
    double SidebarEntryWidth,
    double StatusBarMinHeight,
    double PanelPadding,
    double IslandRadius = 10,
    double IslandGap = 6,
    double StripeWidth = 38,
    double JumpBarHeight = 26);

/// <summary>一次布局计算的结果；Only 描述当前窗口下应生效的状态，不修改用户持久化偏好。</summary>
public sealed record WorkspaceLayoutPlan(
    bool ShowLeft,
    bool ShowRight,
    bool ShowBottom,
    double LeftWidth,
    double RightWidth,
    double BottomHeight,
    bool RightTemporarilyCollapsed,
    bool UseToolbarOverflow);

/// <summary>
/// 工作区骨架的纯布局规则：面板尺寸夹紧、窄窗口时优先压缩面板、必要时临时收起未聚焦检查器、
/// 以及工具栏次级动作的溢出阈值。所有输入为 DIP。
/// </summary>
public static class LayoutRules
{
    public const double MinWindowWidth = 960;
    public const double MinWindowHeight = 620;
    public const double DefaultWindowWidth = 1440;
    public const double DefaultWindowHeight = 900;

    public const double DefaultLeftWidth = 250;
    public const double MinLeftWidth = 180;
    public const double MaxLeftWidth = 400;

    public const double DefaultRightWidth = 320;
    public const double MinRightWidth = 240;
    public const double MaxRightWidth = 480;

    public const double DefaultBottomHeight = 220;
    public const double MinBottomHeight = 120;

    public const double MinEditorWidth = 480;
    public const double MinEditorHeight = 240;
    public const double SplitterHit = 6;

    public const double StandardToolbarOverflowWidth = 1120;
    public const double CompactToolbarOverflowWidth = 1040;

    public static DensityMetrics GetDensityMetrics(UiDensity density, bool useIslandsLayout = true) => density == UiDensity.Compact
        ? new DensityMetrics(
            ToolbarHeight: 34,
            TabBarHeight: 30,
            PanelHeaderHeight: 28,
            ControlMinHeight: 24,
            RowMinHeight: 22,
            SidebarEntryWidth: 32,
            StatusBarMinHeight: 22,
            PanelPadding: 6,
            IslandRadius: useIslandsLayout ? 8 : 0,
            IslandGap: useIslandsLayout ? 4 : 1,
            StripeWidth: 32,
            JumpBarHeight: 22)
        : new DensityMetrics(
            ToolbarHeight: 40,
            TabBarHeight: 36,
            PanelHeaderHeight: 34,
            ControlMinHeight: 28,
            RowMinHeight: 26,
            SidebarEntryWidth: 38,
            StatusBarMinHeight: 26,
            PanelPadding: 8,
            IslandRadius: useIslandsLayout ? 10 : 0,
            IslandGap: useIslandsLayout ? 6 : 1,
            StripeWidth: 38,
            JumpBarHeight: 26);

    public static double ClampLeftWidth(double width) =>
        Sanitize(width, DefaultLeftWidth, MinLeftWidth, MaxLeftWidth);

    public static double ClampRightWidth(double width) =>
        Sanitize(width, DefaultRightWidth, MinRightWidth, MaxRightWidth);

    public static double ClampBottomHeight(double height) =>
        double.IsFinite(height) && height > 0 ? Math.Max(MinBottomHeight, height) : DefaultBottomHeight;

    public static WorkspaceLayoutPlan Compute(
        double windowWidth,
        double windowHeight,
        IdeUiPreferences preferences,
        bool rightInspectorFocused = false)
    {
        var prefs = preferences.Normalize();
        var density = GetDensityMetrics(prefs.Density);
        var width = double.IsFinite(windowWidth) && windowWidth > 0
            ? windowWidth
            : DefaultWindowWidth;
        var height = double.IsFinite(windowHeight) && windowHeight > 0
            ? windowHeight
            : DefaultWindowHeight;

        var showLeft = prefs.IsLeftSidebarVisible;
        var userShowRight = prefs.IsRightInspectorVisible;
        var showBottom = prefs.IsBottomDebugAreaVisible;

        var leftWidth = prefs.LeftPaneWidth;
        var rightWidth = prefs.RightPaneWidth;
        var showRight = userShowRight;
        var temporarilyCollapsed = false;
        var splitterTotal = (showLeft ? SplitterHit : 0) + (userShowRight ? SplitterHit : 0);

        if (userShowRight)
        {
            var availablePanels = width - splitterTotal - MinEditorWidth;

            if (showLeft)
            {
                if (leftWidth + rightWidth > availablePanels)
                {
                    if (leftWidth + MinRightWidth <= availablePanels)
                    {
                        rightWidth = Math.Max(MinRightWidth, availablePanels - leftWidth);
                    }
                    else
                    {
                        rightWidth = MinRightWidth;
                        leftWidth = Math.Max(MinLeftWidth, availablePanels - MinRightWidth);
                    }
                }
            }
            else if (rightWidth > availablePanels)
            {
                rightWidth = Math.Max(MinRightWidth, availablePanels);
            }

            var minimumRequired = MinRightWidth + SplitterHit + MinEditorWidth
                + (showLeft ? MinLeftWidth + SplitterHit : 0);
            if (width < minimumRequired && !rightInspectorFocused)
            {
                showRight = false;
                temporarilyCollapsed = true;
                leftWidth = Math.Min(prefs.LeftPaneWidth, Math.Max(MinLeftWidth, width - SplitterHit - MinEditorWidth));
            }
            else if (showLeft)
            {
                var maxLeft = width - (showRight ? SplitterHit * 2 + rightWidth : SplitterHit) - MinEditorWidth;
                if (leftWidth > maxLeft)
                {
                    leftWidth = Math.Max(MinLeftWidth, maxLeft);
                }
            }
        }
        else if (showLeft)
        {
            var maxLeft = width - SplitterHit - MinEditorWidth;
            if (leftWidth > maxLeft)
            {
                leftWidth = Math.Max(MinLeftWidth, maxLeft);
            }
        }

        var maxBottom = Math.Max(
            MinBottomHeight,
            height - density.ToolbarHeight - density.StatusBarMinHeight - MinEditorHeight);
        var bottomHeight = Math.Min(prefs.BottomPaneHeight, maxBottom);

        var overflowThreshold = prefs.Density == UiDensity.Compact
            ? CompactToolbarOverflowWidth
            : StandardToolbarOverflowWidth;
        var useToolbarOverflow = width < overflowThreshold;

        return new WorkspaceLayoutPlan(
            ShowLeft: showLeft,
            ShowRight: showRight,
            ShowBottom: showBottom,
            LeftWidth: showLeft ? Math.Max(MinLeftWidth, leftWidth) : 0,
            RightWidth: showRight ? Math.Max(MinRightWidth, rightWidth) : 0,
            BottomHeight: showBottom ? bottomHeight : 0,
            RightTemporarilyCollapsed: temporarilyCollapsed,
            UseToolbarOverflow: useToolbarOverflow);
    }

    private static double Sanitize(double value, double fallback, double min, double max)
        => double.IsFinite(value) && value > 0 ? Math.Clamp(value, min, max) : fallback;
}
