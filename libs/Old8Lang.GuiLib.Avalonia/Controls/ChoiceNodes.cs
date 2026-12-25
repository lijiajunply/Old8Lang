using System.Globalization;
using Avalonia.Controls;

namespace Old8Lang.GuiLib.Avalonia.Controls;

internal sealed class CheckboxNode : BoundNode
{
    private readonly CheckBox _box = new();

    public CheckboxNode(GuiView view, GuiSession session) : base(view, session)
    {
        _box.IsCheckedChanged += (_, _) => WriteBack(_box.IsChecked == true);
    }

    public override Control Control => _box;

    protected override void Apply(GuiView view) => ApplyQuietly(() =>
    {
        _box.Content = ((CheckboxGuiView)view).Label;
        _box.IsChecked = (bool)Binding.Get();
    });
}

internal sealed class SelectNode : BoundNode
{
    private readonly ComboBox _box = new();

    public SelectNode(GuiView view, GuiSession session) : base(view, session)
    {
        _box.SelectionChanged += (_, _) =>
        {
            // 选项列表替换时会短暂没有选中项，不当作用户操作。
            if (_box.SelectedItem is string selected)
            {
                WriteBack(selected);
            }
        };
    }

    public override Control Control => _box;

    protected override void Apply(GuiView view) => ApplyQuietly(() =>
    {
        var options = ((SelectGuiView)view).Options;

        // 选项未变化时不替换，避免关闭正在展开的下拉列表。
        if (_box.ItemsSource is not IReadOnlyList<string> current || !current.SequenceEqual(options, StringComparer.Ordinal))
        {
            _box.ItemsSource = options;
        }

        var value = (string)Binding.Get();
        _box.SelectedItem = options.Contains(value, StringComparer.Ordinal) ? value : null;
    });
}

internal sealed class SliderNode : BoundNode
{
    private readonly Slider _slider = new() { MinWidth = 160 };

    public SliderNode(GuiView view, GuiSession session) : base(view, session)
    {
        _slider.ValueChanged += (_, args) => WriteBack(args.NewValue);
    }

    public override Control Control => _slider;

    protected override void Apply(GuiView view) => ApplyQuietly(() =>
    {
        var slider = (SliderGuiView)view;
        _slider.Minimum = slider.Min;
        _slider.Maximum = slider.Max;
        _slider.Value = Convert.ToDouble(Binding.Get(), CultureInfo.InvariantCulture);
    });
}
