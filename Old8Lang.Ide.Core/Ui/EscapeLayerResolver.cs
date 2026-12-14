namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// Esc 按键分层消费动作：从最上层临时界面开始，一次只消费一层。
/// </summary>
public enum EscapeAction
{
    None,
    CloseCompletionOrHover,
    ClosePopupMenu,
    CloseSettingsOverlay,
    CloseSearchOverlay,
    ReturnFocusToEditor
}

/// <summary>
/// 当前窗口临时界面与焦点层级快照。
/// </summary>
public readonly record struct EscapeLayerState(
    bool HasCompletionOrHover,
    bool HasOpenPopupMenu,
    bool HasSearchOverlay,
    bool IsFocusInToolPanel,
    bool IsFocusInEditor,
    bool HasSettingsOverlay = false);

/// <summary>
/// 决定一次 Esc 应消费哪一层：
/// 补全/悬停 → 菜单浮层 → 设置中心浮层 → 搜索/上下文浮层 → 工具面板焦点返回编辑器。
/// </summary>
public static class EscapeLayerResolver
{
    public static EscapeAction Resolve(EscapeLayerState state)
    {
        if (state.HasCompletionOrHover) return EscapeAction.CloseCompletionOrHover;
        if (state.HasOpenPopupMenu) return EscapeAction.ClosePopupMenu;
        if (state.HasSettingsOverlay) return EscapeAction.CloseSettingsOverlay;
        if (state.HasSearchOverlay) return EscapeAction.CloseSearchOverlay;
        if (state.IsFocusInToolPanel && !state.IsFocusInEditor) return EscapeAction.ReturnFocusToEditor;
        return EscapeAction.None;
    }
}
