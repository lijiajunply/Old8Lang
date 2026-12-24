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

    /// <summary>
    /// 直接子视图。校验与状态收集都通过它遍历整棵树，容器类视图必须覆盖。
    /// </summary>
    public virtual IReadOnlyList<GuiView> ChildViews => [];

    /// <summary>
    /// 控件绑定的状态；有绑定的控件必须覆盖，否则状态变化不会触发刷新。
    /// </summary>
    public virtual GuiBinding? ValueBinding => null;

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

    /// <summary>复制自身并设置标识，适用于没有其他修饰符的视图。</summary>
    protected GuiView CloneWithKey(string id)
    {
        var copy = (GuiView)MemberwiseClone();
        copy.KeyId = id;
        return copy;
    }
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
    public ButtonGuiView(string label, Action action) : this(label, () =>
    {
        action();
        return Task.CompletedTask;
    })
    {
    }

    /// <summary>动作可以异步；返回的任务结束前，同一个按钮不会再次触发</summary>
    public ButtonGuiView(string label, Func<Task> action)
    {
        Label = label;
        Action = action;
    }

    public string Label { get; }

    public Func<Task> Action { get; }

    protected override GuiView WithKey(string id) => CloneWithKey(id);
}

/// <summary>
/// 一个按钮控件的执行状态：上一次点击的动作结束前忽略新的点击。随控件而不是视图描述保存，刷新后仍然有效
/// </summary>
public sealed class GuiButtonRunner
{
    private Task _running = Task.CompletedTask;

    /// <returns>当前动作的任务；点击被忽略时返回仍在执行的那一个</returns>
    public Task Click(GuiSession session, ButtonGuiView button)
    {
        if (_running.IsCompleted)
        {
            _running = session.DispatchAction(button.Action);
        }

        return _running;
    }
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

    public override IReadOnlyList<GuiView> ChildViews => Children;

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

    public override IReadOnlyList<GuiView> ChildViews => [Child];

    public double PaddingValue { get; }

    protected override GuiView WithKey(string id) => new PaddingGuiView(Child, PaddingValue, id);
}

public sealed class TextFieldGuiView : GuiView
{
    public TextFieldGuiView(string hint, GuiBinding binding)
    {
        binding.RequireKind("Gui.TextField", 2, GuiValueKind.String);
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

    public override GuiBinding ValueBinding => Binding;

    protected override GuiView WithKey(string id) => new TextFieldGuiView(Hint, Binding, id);
}
