namespace Old8Lang.GuiLib;

public enum GuiStackOrientation
{
    Vertical,
    Horizontal
}

/// <summary>
/// 不可变视图描述基类。修饰符返回新描述，原描述可继续复用。
/// </summary>
public abstract class GuiView
{
    public string? KeyId { get; private set; }

    public GuiView Padding(double value)
    {
        var padding = GuiErrors.RequireFiniteNumber("Padding", 1, value, "边距");
        if (padding < 0)
        {
            throw GuiErrors.Argument("Padding", 1, $"边距必须是非负有限数值，实际为 {padding}");
        }

        return new PaddingGuiView(this, padding);
    }

    public virtual GuiView FontSize(double fontSize) =>
        throw GuiErrors.Modifier("FontSize", "只能用于文本视图");

    public virtual GuiView Spacing(double spacing) =>
        throw GuiErrors.Modifier("Spacing", "只能用于 VStack 或 HStack 视图");

    public GuiView Key(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw GuiErrors.Argument("Key", 1, "必须是非空字符串标识");
        }

        return WithKey(id);
    }

    protected void SetKeyId(string? key) => KeyId = key;

    protected abstract GuiView WithKey(string id);
}

public sealed class TextGuiView : GuiView
{
    public TextGuiView(string text)
    {
        Text = text;
    }

    private TextGuiView(string text, double? fontSize, string? key)
    {
        Text = text;
        FontSizeValue = fontSize;
        SetKeyId(key);
    }

    public string Text { get; }

    public double? FontSizeValue { get; }

    public override GuiView FontSize(double fontSize)
    {
        var size = GuiErrors.RequireFiniteNumber("FontSize", 1, fontSize, "字号");
        if (size <= 0)
        {
            throw GuiErrors.Argument("FontSize", 1, $"字号必须是正的有限数值，实际为 {size}");
        }

        return new TextGuiView(Text, size, KeyId);
    }

    protected override GuiView WithKey(string id) => new TextGuiView(Text, FontSizeValue, id);
}

public sealed class ButtonGuiView : GuiView
{
    public ButtonGuiView(string label, Action action)
    {
        Label = label;
        Action = action;
    }

    private ButtonGuiView(string label, Action action, string? key)
    {
        Label = label;
        Action = action;
        SetKeyId(key);
    }

    public string Label { get; }

    public Action Action { get; }

    protected override GuiView WithKey(string id) => new ButtonGuiView(Label, Action, id);
}

public class StackGuiView : GuiView
{
    public StackGuiView(GuiStackOrientation orientation, IReadOnlyList<GuiView> children)
    {
        Orientation = orientation;
        Children = children;
    }

    private StackGuiView(GuiStackOrientation orientation, IReadOnlyList<GuiView> children, double? spacing, string? key)
    {
        Orientation = orientation;
        Children = children;
        SpacingValue = spacing;
        SetKeyId(key);
    }

    public GuiStackOrientation Orientation { get; }

    public IReadOnlyList<GuiView> Children { get; }

    public double? SpacingValue { get; }

    public override GuiView Spacing(double spacing)
    {
        var value = GuiErrors.RequireFiniteNumber("Spacing", 1, spacing, "间距");
        if (value < 0)
        {
            throw GuiErrors.Argument("Spacing", 1, $"间距必须是非负有限数值，实际为 {value}");
        }

        return new StackGuiView(Orientation, Children, value, KeyId);
    }

    protected override GuiView WithKey(string id) => new StackGuiView(Orientation, Children, SpacingValue, id);
}

public sealed class PaddingGuiView : GuiView
{
    public PaddingGuiView(GuiView child, double padding)
    {
        Child = child;
        PaddingValue = padding;
    }

    private PaddingGuiView(GuiView child, double padding, string? key)
    {
        Child = child;
        PaddingValue = padding;
        SetKeyId(key);
    }

    public GuiView Child { get; }

    public double PaddingValue { get; }

    protected override GuiView WithKey(string id) => new PaddingGuiView(Child, PaddingValue, id);
}

public sealed class TextFieldGuiView : GuiView
{
    public TextFieldGuiView(string hint, GuiBinding binding)
    {
        Hint = hint;
        Binding = binding;
    }

    private TextFieldGuiView(string hint, GuiBinding binding, string? key)
    {
        Hint = hint;
        Binding = binding;
        SetKeyId(key);
    }

    public string Hint { get; }

    public GuiBinding Binding { get; }

    protected override GuiView WithKey(string id) => new TextFieldGuiView(Hint, Binding, id);
}
