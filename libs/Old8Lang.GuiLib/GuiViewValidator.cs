namespace Old8Lang.GuiLib;

/// <summary>
/// 校验整棵视图描述树，挂载或更新前调用。
/// </summary>
public static class GuiViewValidator
{
    public static void Validate(GuiView? root)
    {
        if (root is null)
        {
            throw new GuiException("Gui.Run: Body 必须返回一个 Gui 视图");
        }

        ValidateNode(root);
    }

    private static void ValidateNode(GuiView view)
    {
        switch (view)
        {
            case TextGuiView text:
                if (text.FontSizeValue is { } size && (double.IsNaN(size) || double.IsInfinity(size) || size <= 0))
                {
                    throw new GuiException($"Gui.Text: 字号必须是正的有限数值，实际为 {size}");
                }
                break;

            case ButtonGuiView button:
                if (button.Action is null)
                {
                    throw new GuiException("Gui.Button: 操作回调不能为空");
                }
                break;

            case StackGuiView stack:
                ValidateSiblings(stack.Children);
                foreach (var child in stack.Children)
                {
                    ValidateNode(child);
                }
                break;

            case PaddingGuiView padding:
                if (double.IsNaN(padding.PaddingValue) || double.IsInfinity(padding.PaddingValue) ||
                    padding.PaddingValue < 0)
                {
                    throw new GuiException($"Gui.Padding: 边距必须是非负有限数值，实际为 {padding.PaddingValue}");
                }
                ValidateNode(padding.Child);
                break;

            case TextFieldGuiView:
                break;

            default:
                throw new GuiException($"Gui.Run: 不支持的视图类型 {view.GetType().Name}");
        }
    }

    private static void ValidateSiblings(IReadOnlyList<GuiView> children)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var child in children)
        {
            var key = child.KeyId;
            if (key is null)
            {
                continue;
            }

            if (!seen.Add(key))
            {
                throw new GuiException($"Gui.Key: 同级视图存在重复标识 '{key}'");
            }
        }
    }
}
