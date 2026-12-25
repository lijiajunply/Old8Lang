using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Styling;

namespace Old8Lang.GuiLib.Avalonia.Controls;

/// <summary>
/// 只读表格：表头加可虚拟化列表，只为可见行创建控件
/// </summary>
internal sealed class TableNode : GuiNode
{
    private static readonly Thickness RowPadding = new(8, 4);

    private readonly ListBox _rows = new();
    private readonly ContentControl _header = new() { Padding = default };
    private readonly BoundedHeightHost _host;
    private IReadOnlyList<string> _columns = [];

    public TableNode(GuiView view, GuiSession session) : base(view, session)
    {
        _rows.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>())
        {
            Setters = { new Setter(global::Avalonia.Controls.Primitives.TemplatedControl.PaddingProperty, RowPadding) }
        });
        DockPanel.SetDock(_header, Dock.Top);
        _host = new BoundedHeightHost { Child = new DockPanel { Children = { _header, _rows } } };
    }

    public override Control Control => _host;

    protected override void Apply(GuiView view)
    {
        var table = (TableGuiView)view;
        if (!_columns.SequenceEqual(table.Columns, StringComparer.Ordinal))
        {
            _columns = table.Columns;
            _header.Content = CreateRow(_columns, isHeader: true);
            _rows.ItemTemplate = new FuncDataTemplate<IReadOnlyList<string>>((cells, _) =>
                cells is null ? null : CreateRow(cells, isHeader: false));
        }

        // 内容未变化时保留原列表，滚动位置和选中行不受刷新影响。
        if (_rows.ItemsSource is not IReadOnlyList<IReadOnlyList<string>> current || !HasSameCells(current, table.Rows))
        {
            _rows.ItemsSource = table.Rows;
        }
    }

    private static bool HasSameCells(
        IReadOnlyList<IReadOnlyList<string>> current, IReadOnlyList<IReadOnlyList<string>> next) =>
        current.Count == next.Count &&
        current.Zip(next).All(pair => pair.First.SequenceEqual(pair.Second, StringComparer.Ordinal));

    private static Grid CreateRow(IReadOnlyList<string> cells, bool isHeader)
    {
        var grid = new Grid { ColumnSpacing = 12, Margin = isHeader ? RowPadding : default };
        for (var i = 0; i < cells.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            var block = new TextBlock
            {
                Text = cells[i],
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = isHeader ? FontWeight.SemiBold : FontWeight.Normal
            };
            Grid.SetColumn(block, i);
            grid.Children.Add(block);
        }

        return grid;
    }
}
