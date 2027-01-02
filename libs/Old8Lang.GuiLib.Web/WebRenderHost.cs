using System.Globalization;
using System.Text.Json;

namespace Old8Lang.GuiLib.Web;

/// <summary>
/// 服务端 Web 渲染宿主：持有窗口节点树，复用 <see cref="GuiChildReconciler.MatchOldIndices"/>
/// 分配单调唯一 <c>nodeId</c> 并管理 <see cref="GuiButtonRunner"/> 生命周期，把视图变化投影为协议帧。
/// </summary>
public sealed class WebRenderHost : IGuiRenderHost
{
    private sealed class WebNode
    {
        public required string NodeId { get; init; }
        public required GuiView View { get; set; }
        public List<WebNode> Children { get; } = [];
        public GuiButtonRunner? Runner { get; set; }
        public bool Busy { get; set; }
    }

    private readonly string _windowId;
    private readonly GuiSession _session;
    private readonly Action<GuiOutboundMessage> _send;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, WebNode> _nodesById = new(StringComparer.Ordinal);
    private WebNode? _root;
    private int _nextNodeId = 1;
    private bool _closed;

    /// <summary>
    /// 创建一个窗口渲染宿主。
    /// </summary>
    /// <param name="windowId">窗口唯一标识。</param>
    /// <param name="session">所属 GUI 会话。</param>
    /// <param name="send">出站协议帧发送回调（必须线程安全）。</param>
    public WebRenderHost(string windowId, GuiSession session, Action<GuiOutboundMessage> send)
    {
        _windowId = string.IsNullOrWhiteSpace(windowId) ? throw new ArgumentException("窗口标识不能为空", nameof(windowId)) : windowId;
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _send = send ?? throw new ArgumentNullException(nameof(send));
    }

    /// <summary>窗口标题（mount 快照重放时使用最新标题）。</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>窗口唯一标识。</summary>
    public string WindowId => _windowId;

    /// <summary>是否已关闭。</summary>
    public bool IsClosed => _closed;

    /// <summary>最近一次渲染的根节点数量（测试辅助）。</summary>
    public int AllocatedNodeCount => _nodesById.Count;

    /// <inheritdoc />
    public void Mount(GuiView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        lock (_gate)
        {
            _nodesById.Clear();
            _root = BuildNewNode(view);
            RebuildNodeIndex(_root);
            _closed = false;
            _send(GuiWebProtocol.Mount(_windowId, Title, ToProtocolNode(_root)));
        }
    }

    /// <inheritdoc />
    public void Update(GuiView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        lock (_gate)
        {
            if (_root is null || _closed)
            {
                return;
            }

            _root = ReconcileNode(_root, view);
            _nodesById.Clear();
            RebuildNodeIndex(_root);
            _send(GuiWebProtocol.Update(_windowId, ToProtocolNode(_root)));
        }
    }

    /// <inheritdoc />
    public void Close()
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            _nodesById.Clear();
            _send(GuiWebProtocol.Close(_windowId));
        }
    }

    /// <summary>生成当前窗口的最新 mount 快照（重连时重放）。</summary>
    public GuiOutboundMessage CreateMountSnapshot()
    {
        lock (_gate)
        {
            return new GuiOutboundMessage
            {
                Type = "mount",
                WindowId = _windowId,
                Title = Title,
                Root = _root is null ? null : ToProtocolNode(_root)
            };
        }
    }

    /// <summary>
    /// 处理按钮点击；异步动作执行期间忽略重入并按需发送 busy 回执帧。
    /// </summary>
    /// <returns>节点存在且可点击时返回 true。</returns>
    public bool HandleClick(string nodeId)
    {
        WebNode? node;
        lock (_gate)
        {
            if (_closed || !_nodesById.TryGetValue(nodeId, out node) || node.View is not ButtonGuiView)
            {
                return false;
            }

            if (node.Runner is null)
            {
                node.Runner = new GuiButtonRunner();
            }

            if (node.Busy)
            {
                return true;
            }

            var button = (ButtonGuiView)node.View;
            var task = node.Runner.Click(_session, button);
            if (task.IsCompleted)
            {
                return true;
            }

            if (_closed || !_nodesById.TryGetValue(node.NodeId, out var current) || !ReferenceEquals(current, node))
            {
                return true;
            }

            node.Busy = true;
            _send(GuiWebProtocol.Busy(_windowId, node.NodeId, true));
            _ = CompleteBusyAsync(node, task);
            return true;
        }
    }

    private async Task CompleteBusyAsync(WebNode node, Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 异步动作错误由会话统一收口；此处只负责清除忙碌态。
        }

        lock (_gate)
        {
            if (_closed || !node.Busy || !_nodesById.TryGetValue(node.NodeId, out var current) ||
                !ReferenceEquals(current, node))
            {
                return;
            }

            node.Busy = false;
            _send(GuiWebProtocol.Busy(_windowId, node.NodeId, false));
        }
    }

    /// <summary>
    /// 处理控件值变化；严格校验值与控件类型/绑定，非法帧忽略并返回 false。
    /// </summary>
    public bool HandleChange(string nodeId, JsonElement value)
    {
        WebNode? node;
        lock (_gate)
        {
            if (_closed || !_nodesById.TryGetValue(nodeId, out node))
            {
                return false;
            }
        }

        switch (node.View)
        {
            case TextFieldGuiView textField when value.ValueKind == JsonValueKind.String:
                var text = value.GetString() ?? string.Empty;
                _session.DispatchAction(() => textField.Binding.Set(text));
                return true;
            case CheckboxGuiView checkbox when value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                var isChecked = value.GetBoolean();
                _session.DispatchAction(() => checkbox.Binding.Set(isChecked));
                return true;
            case SelectGuiView select when value.ValueKind == JsonValueKind.String:
                var selected = value.GetString() ?? string.Empty;
                if (!select.Options.Contains(selected, StringComparer.Ordinal))
                {
                    return false;
                }

                _session.DispatchAction(() => select.Binding.Set(selected));
                return true;
            case SliderGuiView slider when value.ValueKind == JsonValueKind.Number:
                if (!value.TryGetDouble(out var number) || !double.IsFinite(number))
                {
                    return false;
                }

                var clamped = Math.Clamp(number, slider.Min, slider.Max);
                _session.DispatchAction(() => slider.Binding.Set(clamped));
                return true;
            default:
                return false;
        }
    }

    private WebNode BuildNewNode(GuiView view)
    {
        var node = new WebNode
        {
            NodeId = $"n{_nextNodeId++}",
            View = view,
            Runner = view is ButtonGuiView ? new GuiButtonRunner() : null
        };
        foreach (var child in view.ChildViews)
        {
            node.Children.Add(BuildNewNode(child));
        }

        return node;
    }

    private WebNode ReconcileNode(WebNode oldNode, GuiView newView)
    {
        if (!string.Equals(GuiChildReconciler.GetKind(oldNode.View), GuiChildReconciler.GetKind(newView),
                StringComparison.Ordinal))
        {
            return BuildNewNode(newView);
        }

        oldNode.View = newView;
        if (newView is ButtonGuiView && oldNode.Runner is null)
        {
            oldNode.Runner = new GuiButtonRunner();
        }

        var newChildren = newView.ChildViews;
        var oldViews = new List<GuiView>(oldNode.Children.Count);
        foreach (var child in oldNode.Children)
        {
            oldViews.Add(child.View);
        }

        var oldIndices = GuiChildReconciler.MatchOldIndices(oldViews, newChildren);
        var reconciled = new List<WebNode>(newChildren.Count);
        for (var i = 0; i < newChildren.Count; i++)
        {
            if (oldIndices[i] is { } oldIndex)
            {
                reconciled.Add(ReconcileNode(oldNode.Children[oldIndex], newChildren[i]));
            }
            else
            {
                reconciled.Add(BuildNewNode(newChildren[i]));
            }
        }

        oldNode.Children.Clear();
        oldNode.Children.AddRange(reconciled);
        return oldNode;
    }

    private void RebuildNodeIndex(WebNode node)
    {
        _nodesById[node.NodeId] = node;
        foreach (var child in node.Children)
        {
            RebuildNodeIndex(child);
        }
    }

    private static GuiWebNode ToProtocolNode(WebNode node)
    {
        var protocol = new GuiWebNode
        {
            NodeId = node.NodeId,
            Kind = KindName(node.View)
        };

        switch (node.View)
        {
            case TextGuiView text:
                protocol.Text = text.Text;
                protocol.FontSize = text.FontSizeValue;
                break;
            case ButtonGuiView button:
                protocol.Label = button.Label;
                protocol.Busy = node.Busy;
                break;
            case StackGuiView stack:
                protocol.Spacing = stack.SpacingValue;
                protocol.Children = [.. node.Children.Select(ToProtocolNode)];
                break;
            case PaddingGuiView padding:
                protocol.Padding = padding.PaddingValue;
                protocol.Child = node.Children.Count > 0 ? ToProtocolNode(node.Children[0]) : null;
                break;
            case TextFieldGuiView textField:
                protocol.Value = textField.Binding.Get() as string ?? string.Empty;
                protocol.Placeholder = textField.Hint;
                break;
            case CheckboxGuiView checkbox:
                protocol.Label = checkbox.Label;
                protocol.Checked = checkbox.Binding.Get() is true;
                break;
            case SelectGuiView select:
                protocol.Options = [.. select.Options];
                protocol.Value = select.Binding.Get() as string;
                break;
            case SliderGuiView slider:
                protocol.Min = slider.Min;
                protocol.Max = slider.Max;
                protocol.NumberValue = Convert.ToDouble(slider.Binding.Get(), CultureInfo.InvariantCulture);
                break;
            case ScrollGuiView:
                protocol.Child = node.Children.Count > 0 ? ToProtocolNode(node.Children[0]) : null;
                break;
            case TableGuiView table:
                protocol.Columns = [.. table.Columns];
                protocol.Rows = [.. table.Rows.Select(row => row.ToList())];
                break;
        }

        return protocol;
    }

    private static string KindName(GuiView view) => view switch
    {
        TextGuiView => "text",
        ButtonGuiView => "button",
        StackGuiView stack => stack.Orientation == GuiStackOrientation.Vertical ? "vstack" : "hstack",
        PaddingGuiView => "padding",
        TextFieldGuiView => "textField",
        CheckboxGuiView => "checkbox",
        SelectGuiView => "select",
        SliderGuiView => "slider",
        ScrollGuiView => "scroll",
        TableGuiView => "table",
        _ => throw new GuiException($"WebRenderHost: 不支持的视图类型 {view.GetType().Name}")
    };
}
