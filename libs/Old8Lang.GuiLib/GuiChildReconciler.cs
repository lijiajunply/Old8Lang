namespace Old8Lang.GuiLib;

/// <summary>
/// 同级子视图的复用匹配（不依赖具体 UI 控件）：有键按 Key + 种类匹配，无键按同级位置 + 种类匹配。
/// 返回新子项对应的旧索引，null 表示需要新建；未匹配的旧项由调用方释放。
/// </summary>
public static class GuiChildReconciler
{
    public static string GetKind(GuiView view) => view switch
    {
        PaddingGuiView => "Padding",
        TextGuiView => "Text",
        ButtonGuiView => "Button",
        StackGuiView stack => stack.Orientation == GuiStackOrientation.Vertical ? "VStack" : "HStack",
        TextFieldGuiView => "TextField",
        CheckboxGuiView => "Checkbox",
        SelectGuiView => "Select",
        SliderGuiView => "Slider",
        ScrollGuiView => "Scroll",
        TableGuiView => "Table",
        _ => view.GetType().Name
    };

    public static int?[] MatchOldIndices(IReadOnlyList<GuiView> oldViews, IReadOnlyList<GuiView> newViews)
    {
        ArgumentNullException.ThrowIfNull(oldViews);
        ArgumentNullException.ThrowIfNull(newViews);

        var keyed = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < oldViews.Count; i++)
        {
            if (oldViews[i].KeyId is { } key)
            {
                keyed[key] = i;
            }
        }

        var used = new bool[oldViews.Count];
        var result = new int?[newViews.Count];
        for (var i = 0; i < newViews.Count; i++)
        {
            var child = newViews[i];
            int? match = null;
            if (child.KeyId is { } key)
            {
                if (keyed.TryGetValue(key, out var oldIndex) && !used[oldIndex] &&
                    GetKind(oldViews[oldIndex]) == GetKind(child))
                {
                    match = oldIndex;
                }
            }
            else if (i < oldViews.Count && !used[i] && oldViews[i].KeyId is null &&
                     GetKind(oldViews[i]) == GetKind(child))
            {
                match = i;
            }

            result[i] = match;
            if (match is { } indexValue)
            {
                used[indexValue] = true;
            }
        }

        return result;
    }
}
