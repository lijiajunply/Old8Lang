using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Old8Lang.GuiLib.Avalonia;

/// <summary>
/// 将不可变视图描述树映射为 Avalonia 控件，并按父节点、种类、Key 或同级位置复用。
/// </summary>
internal sealed class AvaloniaRenderHost : IGuiRenderHost
{
    private readonly Window _window;
    private readonly IClassicDesktopStyleApplicationLifetime _lifetime;
    private readonly GuiSession _session;
    private GuiNode? _root;
    private bool _closing;

    public AvaloniaRenderHost(Window window, IClassicDesktopStyleApplicationLifetime lifetime, GuiSession session)
    {
        _window = window;
        _lifetime = lifetime;
        _session = session;
    }

    public void Mount(GuiView view)
    {
        _root = BuildNode(view, null);
        _root.Session = _session;
        _window.Content = _root.Control;
    }

    public void Update(GuiView view)
    {
        if (_root is null)
        {
            Mount(view);
            return;
        }

        if (_root.Kind != GuiChildReconciler.GetKind(view))
        {
            DisposeNode(_root);
            _root = BuildNode(view, null);
            _root.Session = _session;
            _window.Content = _root.Control;
            return;
        }

        UpdateNode(_root, view, null);
    }

    public void Close()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        if (_root is not null)
        {
            DisposeNode(_root);
            _root = null;
        }

        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _window.Close();
            }
            catch (Exception caughtException) when (caughtException is ObjectDisposedException or AggregateException or InvalidOperationException or IOException or System.Net.Sockets.SocketException or OperationCanceledException) {
                // 窗口可能尚未显示或已关闭
            }

            _lifetime.Shutdown();
        });
    }

    private GuiNode BuildNode(GuiView view, GuiNode? parent)
    {
        switch (view)
        {
            case PaddingGuiView padding:
            {
                var border = new Border { Padding = new Thickness(padding.PaddingValue) };
                var node = new GuiNode(view, border) { Session = _session };
                node.SingleChild = BuildNode(padding.Child, node);
                border.Child = node.SingleChild.Control;
                parent?.Children.Add(node);
                return node;
            }
            case TextGuiView text:
            {
                var block = new TextBlock
                {
                    Text = text.Text,
                    FontSize = text.FontSizeValue ?? 14,
                    TextWrapping = TextWrapping.Wrap
                };
                var node = new GuiNode(view, block) { Session = _session };
                parent?.Children.Add(node);
                return node;
            }
            case ButtonGuiView button:
            {
                var control = new Button { Content = button.Label };
                var node = new GuiNode(view, control) { ButtonAction = button.Action, Session = _session };
                control.Click += (_, _) =>
                {
                    var action = node.ButtonAction;
                    if (action is not null)
                    {
                        node.Session?.DispatchAction(action);
                    }
                };
                parent?.Children.Add(node);
                return node;
            }
            case StackGuiView stack:
            {
                var panel = new StackPanel
                {
                    Orientation = stack.Orientation == GuiStackOrientation.Vertical
                        ? Orientation.Vertical
                        : Orientation.Horizontal,
                    Spacing = stack.SpacingValue ?? 0
                };
                var node = new GuiNode(view, panel) { Session = _session };
                foreach (var child in stack.Children)
                {
                    var childNode = BuildNode(child, node);
                    panel.Children.Add(childNode.Control);
                }

                parent?.Children.Add(node);
                return node;
            }
            case TextFieldGuiView textField:
            {
                var box = new TextBox
                {
                    PlaceholderText = textField.Hint,
                    Text = textField.Binding.Get()
                };
                var node = new GuiNode(view, box) { Session = _session };
                node.Binding = textField.Binding;
                node.TextChangedHandler = (_, _) =>
                {
                    if (node.SuppressTextWrite || node.Binding is null)
                    {
                        return;
                    }

                    var current = node.Binding.Get();
                    var text = box.Text ?? string.Empty;
                    if (!string.Equals(current, text, StringComparison.Ordinal))
                    {
                        node.PendingText = null;
                        node.Binding.Set(text);
                    }
                };
                box.TextChanged += node.TextChangedHandler;
                box.LostFocus += (_, _) => node.ApplyPendingText();
                parent?.Children.Add(node);
                return node;
            }
            default:
                throw new GuiException($"Gui.Run: 不支持的视图类型 {view.GetType().Name}");
        }
    }

    private void UpdateNode(GuiNode node, GuiView view, GuiNode? parent)
    {
        node.View = view;
        node.Session = parent?.Session ?? node.Session;
        switch (view)
        {
            case PaddingGuiView padding when node.Control is Border border:
                border.Padding = new Thickness(padding.PaddingValue);
                if (node.SingleChild is null)
                {
                    node.SingleChild = BuildNode(padding.Child, node);
                    border.Child = node.SingleChild.Control;
                }
                else if (node.SingleChild.Kind != GuiChildReconciler.GetKind(padding.Child))
                {
                    DisposeNode(node.SingleChild);
                    node.SingleChild = BuildNode(padding.Child, node);
                    border.Child = node.SingleChild.Control;
                }
                else
                {
                    UpdateNode(node.SingleChild, padding.Child, node);
                }

                break;

            case TextGuiView text when node.Control is TextBlock block:
                block.Text = text.Text;
                block.FontSize = text.FontSizeValue ?? 14;
                break;

            case ButtonGuiView button when node.Control is Button control:
                control.Content = button.Label;
                node.ButtonAction = button.Action;
                break;

            case StackGuiView stack when node.Control is StackPanel panel:
                panel.Orientation = stack.Orientation == GuiStackOrientation.Vertical
                    ? Orientation.Vertical
                    : Orientation.Horizontal;
                panel.Spacing = stack.SpacingValue ?? 0;
                ReconcileChildren(node, panel, stack.Children);
                break;

            case TextFieldGuiView textField when node.Control is TextBox box:
                node.Binding = textField.Binding;
                box.PlaceholderText = textField.Hint;
                UpdateTextBox(node, box, textField.Binding);
                break;

            default:
                throw new GuiException($"Gui.Run: 视图类型发生变化时无法复用控件（{node.Kind} -> {GuiChildReconciler.GetKind(view)}）");
        }
    }

    private void ReconcileChildren(GuiNode parentNode, StackPanel panel, IReadOnlyList<GuiView> children)
    {
        var oldChildren = parentNode.Children.ToList();
        var oldViews = oldChildren.Select(node => node.View).ToArray();
        var matches = GuiChildReconciler.MatchOldIndices(oldViews, children);
        var used = new HashSet<GuiNode>();
        var newChildren = new List<GuiNode>(children.Count);
        for (var i = 0; i < children.Count; i++)
        {
            var childView = children[i];
            GuiNode match;
            if (matches[i] is { } oldIndex)
            {
                match = oldChildren[oldIndex];
                used.Add(match);
                UpdateNode(match, childView, parentNode);
            }
            else
            {
                match = BuildNode(childView, null);
            }

            match.Session = parentNode.Session;
            newChildren.Add(match);
        }

        foreach (var old in oldChildren)
        {
            if (!used.Contains(old))
            {
                DisposeNode(old);
            }
        }

        // 只移除真正消失的节点、按需移动复用节点；避免 Clear/Add 把未变化的输入框从视觉树摘下导致失焦或打断 IME。
        var usedControls = newChildren.Select(child => child.Control).ToHashSet();
        for (var i = panel.Children.Count - 1; i >= 0; i--)
        {
            if (!usedControls.Contains(panel.Children[i]))
            {
                panel.Children.RemoveAt(i);
            }
        }

        for (var i = 0; i < newChildren.Count; i++)
        {
            var control = newChildren[i].Control;
            var currentIndex = panel.Children.IndexOf(control);
            if (currentIndex < 0)
            {
                panel.Children.Insert(i, control);
            }
            else if (currentIndex != i)
            {
                panel.Children.Move(currentIndex, i);
            }
        }

        parentNode.Children.Clear();
        parentNode.Children.AddRange(newChildren);
        foreach (var child in newChildren)
        {
            child.Session = parentNode.Session;
        }
    }

    private static void UpdateTextBox(GuiNode node, TextBox box, GuiBinding binding)
    {
        var target = binding.Get();
        if (string.Equals(box.Text ?? string.Empty, target, StringComparison.Ordinal))
        {
            node.PendingText = null;
            return;
        }

        // 输入法组合期间若从外部写入，先延后到失焦/提交后再对齐，避免打断组合。
        if (box.IsFocused)
        {
            node.PendingText = target;
            return;
        }

        ApplyText(node, box, target);
    }

    private static void ApplyText(GuiNode node, TextBox box, string target)
    {
        if (string.Equals(box.Text ?? string.Empty, target, StringComparison.Ordinal))
        {
            return;
        }

        var selectionStart = box.SelectionStart;
        var selectionEnd = box.SelectionEnd;
        var caret = box.CaretIndex;
        node.SuppressTextWrite = true;
        try
        {
            box.Text = target;
            box.SelectionStart = Math.Min(selectionStart, target.Length);
            box.SelectionEnd = Math.Min(selectionEnd, target.Length);
            box.CaretIndex = Math.Min(caret, target.Length);
        }
        finally
        {
            node.SuppressTextWrite = false;
        }
    }

    private void DisposeNode(GuiNode node)
    {
        node.ButtonAction = null;
        node.Session = null;
        if (node.TextChangedHandler is not null && node.Control is TextBox box)
        {
            box.TextChanged -= node.TextChangedHandler;
        }

        node.TextChangedHandler = null;
        node.Binding = null;
        foreach (var child in node.Children)
        {
            DisposeNode(child);
        }

        node.Children.Clear();
        if (node.SingleChild is not null)
        {
            DisposeNode(node.SingleChild);
            node.SingleChild = null;
        }
    }

    private sealed class GuiNode(GuiView view, Control control)
    {
        public GuiView View { get; set; } = view;
        public Control Control { get; } = control;
        public string Kind { get; } = GuiChildReconciler.GetKind(view);
        public GuiSession? Session { get; set; }
        public Action? ButtonAction { get; set; }
        public GuiBinding? Binding { get; set; }
        public EventHandler<TextChangedEventArgs>? TextChangedHandler { get; set; }
        public bool SuppressTextWrite { get; set; }
        public string? PendingText { get; set; }
        public GuiNode? SingleChild { get; set; }
        public List<GuiNode> Children { get; } = [];

        public void ApplyPendingText()
        {
            if (PendingText is not null && Control is TextBox box)
            {
                var target = PendingText;
                PendingText = null;
                ApplyText(this, box, target);
            }
        }

        private static void ApplyText(GuiNode node, TextBox box, string target)
        {
            if (string.Equals(box.Text ?? string.Empty, target, StringComparison.Ordinal))
            {
                return;
            }

            var selectionStart = box.SelectionStart;
            var selectionEnd = box.SelectionEnd;
            var caret = box.CaretIndex;
            node.SuppressTextWrite = true;
            try
            {
                box.Text = target;
                box.SelectionStart = Math.Min(selectionStart, target.Length);
                box.SelectionEnd = Math.Min(selectionEnd, target.Length);
                box.CaretIndex = Math.Min(caret, target.Length);
            }
            finally
            {
                node.SuppressTextWrite = false;
            }
        }
    }
}
