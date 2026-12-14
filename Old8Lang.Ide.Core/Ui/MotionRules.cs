namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// 统一动效时长令牌（单位：毫秒）。
/// 减少动画模式下取消位移与面板动画，颜色反馈上限 50ms；分隔条与代码跳转始终为 0ms。
/// </summary>
public sealed record MotionMetrics(
    bool IsReducedMotion,
    int HoverMs,
    int PressedMs,
    int SelectionMs,
    int MenuOpenMs,
    int MenuCloseMs,
    int PanelOpenMs,
    int PanelCloseMs,
    int SplitterMs,
    int CodeJumpMs,
    bool AllowPopupTranslation)
{
    public TimeSpan HoverDuration => TimeSpan.FromMilliseconds(HoverMs);
    public TimeSpan PressedDuration => TimeSpan.FromMilliseconds(PressedMs);
    public TimeSpan SelectionDuration => TimeSpan.FromMilliseconds(SelectionMs);
    public TimeSpan MenuOpenDuration => TimeSpan.FromMilliseconds(MenuOpenMs);
    public TimeSpan MenuCloseDuration => TimeSpan.FromMilliseconds(MenuCloseMs);
    public TimeSpan PanelOpenDuration => TimeSpan.FromMilliseconds(PanelOpenMs);
    public TimeSpan PanelCloseDuration => TimeSpan.FromMilliseconds(PanelCloseMs);
}

public static class MotionRules
{
    public static bool ResolveReducedMotion(UiMotionPreference preference, bool systemPrefersReducedMotion) =>
        preference switch
        {
            UiMotionPreference.Reduced => true,
            UiMotionPreference.Normal => false,
            _ => systemPrefersReducedMotion
        };

    public static MotionMetrics GetMetrics(bool reducedMotion) => reducedMotion
        ? new MotionMetrics(
            IsReducedMotion: true,
            HoverMs: 40,
            PressedMs: 30,
            SelectionMs: 40,
            MenuOpenMs: 0,
            MenuCloseMs: 0,
            PanelOpenMs: 0,
            PanelCloseMs: 0,
            SplitterMs: 0,
            CodeJumpMs: 0,
            AllowPopupTranslation: false)
        : new MotionMetrics(
            IsReducedMotion: false,
            HoverMs: 100,
            PressedMs: 60,
            SelectionMs: 100,
            MenuOpenMs: 120,
            MenuCloseMs: 80,
            PanelOpenMs: 180,
            PanelCloseMs: 140,
            SplitterMs: 0,
            CodeJumpMs: 0,
            AllowPopupTranslation: true);

    /// <summary>是否允许窗口材质模糊：高对比度、减少动画或系统关闭透明时一律降级为实色。</summary>
    public static bool ShouldUseTransparency(bool highContrast, bool reducedMotion, bool systemReduceTransparency)
        => !highContrast && !reducedMotion && !systemReduceTransparency;
}
