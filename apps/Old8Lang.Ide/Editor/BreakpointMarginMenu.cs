namespace Old8Lang.Ide.Editor;

public enum BreakpointMarginAction
{
    TogglePresence,
    ToggleEnabled,
    ShowAll
}

public sealed record BreakpointMarginMenuItem(string Header, BreakpointMarginAction Action);

/// <summary>
/// 断点边栏与断点列表单行右键共用的菜单模型。
/// 创建断点只在可编辑 Old8 源码上开放；已有断点仍可启禁或移除。
/// </summary>
public static class BreakpointMarginMenuModel
{
    public static IReadOnlyList<BreakpointMarginMenuItem> Build(
        bool hasBreakpoint,
        bool enabled,
        bool canToggleBreakpoint)
    {
        if (!hasBreakpoint && !canToggleBreakpoint)
        {
            return [];
        }

        var items = new List<BreakpointMarginMenuItem>();
        if (hasBreakpoint)
        {
            items.Add(new BreakpointMarginMenuItem(
                enabled ? "禁用断点" : "启用断点",
                BreakpointMarginAction.ToggleEnabled));
            items.Add(new BreakpointMarginMenuItem("移除断点", BreakpointMarginAction.TogglePresence));
        }
        else
        {
            items.Add(new BreakpointMarginMenuItem("添加断点", BreakpointMarginAction.TogglePresence));
        }

        items.Add(new BreakpointMarginMenuItem("查看所有断点", BreakpointMarginAction.ShowAll));
        return items;
    }
}
