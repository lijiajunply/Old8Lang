using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Old8Lang.GuiLib.Avalonia.Controls;

internal sealed class StackNode(GuiView view, GuiSession session) : GuiNode(view, session)
{
    private readonly StackPanel _panel = new();
    private readonly List<GuiNode> _children = [];

    public override Control Control => _panel;

    protected override void Apply(GuiView view)
    {
        var stack = (StackGuiView)view;
        _panel.Orientation = stack.Orientation == GuiStackOrientation.Vertical
            ? Orientation.Vertical
            : Orientation.Horizontal;
        _panel.Spacing = stack.SpacingValue ?? 0;
        Reconcile(stack.Children);
    }

    public override void Dispose()
    {
        base.Dispose();
        _children.ForEach(child => child.Dispose());
        _children.Clear();
    }

    private void Reconcile(IReadOnlyList<GuiView> views)
    {
        var old = _children.ToArray();
        var matches = GuiChildReconciler.MatchOldIndices([.. old.Select(node => node.View)], views);
        var current = new List<GuiNode>(views.Count);
        for (var i = 0; i < views.Count; i++)
        {
            if (matches[i] is { } oldIndex)
            {
                old[oldIndex].Update(views[i]);
                current.Add(old[oldIndex]);
            }
            else
            {
                current.Add(Create(views[i], Session));
            }
        }

        foreach (var removed in old.Except(current))
        {
            removed.Dispose();
        }

        // 只移除真正消失的节点、按需移动复用节点；避免 Clear/Add 把未变化的输入框从视觉树摘下导致失焦或打断 IME。
        var used = current.Select(node => node.Control).ToHashSet();
        for (var i = _panel.Children.Count - 1; i >= 0; i--)
        {
            if (!used.Contains(_panel.Children[i]))
            {
                _panel.Children.RemoveAt(i);
            }
        }

        for (var i = 0; i < current.Count; i++)
        {
            var currentIndex = _panel.Children.IndexOf(current[i].Control);
            if (currentIndex < 0)
            {
                _panel.Children.Insert(i, current[i].Control);
            }
            else if (currentIndex != i)
            {
                _panel.Children.Move(currentIndex, i);
            }
        }

        _children.Clear();
        _children.AddRange(current);
    }
}

/// <summary>只有一个子视图的容器</summary>
internal abstract class SingleChildNode(GuiView view, GuiSession session) : GuiNode(view, session)
{
    private GuiNode? _child;

    protected void ApplyChild(GuiView view, Action<Control> attach)
    {
        if (_child is not null && _child.Kind == GuiChildReconciler.GetKind(view))
        {
            _child.Update(view);
            return;
        }

        _child?.Dispose();
        _child = Create(view, Session);
        attach(_child.Control);
    }

    public override void Dispose()
    {
        base.Dispose();
        _child?.Dispose();
        _child = null;
    }
}

internal sealed class PaddingNode(GuiView view, GuiSession session) : SingleChildNode(view, session)
{
    private readonly Border _border = new();

    public override Control Control => _border;

    protected override void Apply(GuiView view)
    {
        var padding = (PaddingGuiView)view;
        _border.Padding = new Thickness(padding.PaddingValue);
        ApplyChild(padding.Child, control => _border.Child = control);
    }
}

internal sealed class ScrollNode : SingleChildNode
{
    private readonly ScrollViewer _viewer = new();
    private readonly BoundedHeightHost _host;

    public ScrollNode(GuiView view, GuiSession session) : base(view, session)
    {
        _host = new BoundedHeightHost { Child = _viewer };
    }

    public override Control Control => _host;

    protected override void Apply(GuiView view) =>
        ApplyChild(((ScrollGuiView)view).Child, control => _viewer.Content = control);
}

/// <summary>
/// 纵向堆叠给子项的高度是无限的，滚动区域和表格在其中既不会滚动，也无法只绘制可见行。
/// 遇到无限高度时改用固定上限，其他情况填满可用空间。
/// </summary>
internal sealed class BoundedHeightHost : Decorator
{
    public const double MaxHeightInStack = 320;

    protected override Size MeasureOverride(Size availableSize) =>
        base.MeasureOverride(double.IsInfinity(availableSize.Height)
            ? availableSize.WithHeight(MaxHeightInStack)
            : availableSize);
}
