namespace Old8Lang.GuiLib;

/// <summary>复选框，绑定布尔状态</summary>
public sealed class CheckboxGuiView : GuiView
{
    public CheckboxGuiView(string label, GuiBinding binding)
    {
        binding.RequireKind("Gui.Checkbox", 2, GuiValueKind.Bool);
        Label = label;
        Binding = binding;
    }

    public string Label { get; }

    public GuiBinding Binding { get; }

    public override GuiBinding ValueBinding => Binding;

    protected override GuiView WithKey(string id) => CloneWithKey(id);
}

/// <summary>下拉框，绑定字符串状态；状态不在选项中时显示为未选择</summary>
public sealed class SelectGuiView : GuiView
{
    public SelectGuiView(IReadOnlyList<string> options, GuiBinding binding)
    {
        binding.RequireKind("Gui.Select", 2, GuiValueKind.String);
        if (options.Distinct(StringComparer.Ordinal).Count() != options.Count)
        {
            throw GuiErrors.Argument("Gui.Select", 1, "选项不能重复");
        }

        Options = options;
        Binding = binding;
    }

    public IReadOnlyList<string> Options { get; }

    public GuiBinding Binding { get; }

    public override GuiBinding ValueBinding => Binding;

    protected override GuiView WithKey(string id) => CloneWithKey(id);
}

/// <summary>滑块，绑定数值状态；状态超出范围时只影响显示，不会改写状态</summary>
public sealed class SliderGuiView : GuiView
{
    public SliderGuiView(double min, double max, GuiBinding binding)
    {
        Min = GuiErrors.RequireFiniteNumber("Gui.Slider", 1, min, "最小值");
        Max = GuiErrors.RequireFiniteNumber("Gui.Slider", 2, max, "最大值");
        if (Min >= Max)
        {
            throw GuiErrors.Argument("Gui.Slider", 2, $"最大值必须大于最小值，实际为 {Min} 到 {Max}");
        }

        binding.RequireKind("Gui.Slider", 3, GuiValueKind.Number);
        Binding = binding;
    }

    public double Min { get; }

    public double Max { get; }

    public GuiBinding Binding { get; }

    public override GuiBinding ValueBinding => Binding;

    protected override GuiView WithKey(string id) => CloneWithKey(id);
}

/// <summary>可滚动区域</summary>
public sealed class ScrollGuiView(GuiView child) : GuiView
{
    public GuiView Child { get; } = child;

    public override IReadOnlyList<GuiView> ChildViews => [Child];

    protected override GuiView WithKey(string id) => CloneWithKey(id);
}

/// <summary>只读表格；单元格是已格式化的文字，按列顺序排列</summary>
public sealed class TableGuiView : GuiView
{
    public TableGuiView(IReadOnlyList<string> columns, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (columns.Count == 0 || columns.Distinct(StringComparer.Ordinal).Count() != columns.Count)
        {
            throw GuiErrors.Argument("Gui.Table", 1, "必须至少有一列，且列名不能重复");
        }

        Columns = columns;
        Rows = rows;
    }

    public IReadOnlyList<string> Columns { get; }

    public IReadOnlyList<IReadOnlyList<string>> Rows { get; }

    protected override GuiView WithKey(string id) => CloneWithKey(id);
}
