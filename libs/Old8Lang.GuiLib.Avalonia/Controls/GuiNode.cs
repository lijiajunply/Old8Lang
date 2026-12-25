using Avalonia.Controls;

namespace Old8Lang.GuiLib.Avalonia.Controls;

/// <summary>
/// 一个视图描述对应的控件节点。更新时复用控件，释放后不再响应事件
/// </summary>
internal abstract class GuiNode(GuiView view, GuiSession session)
{
    public GuiView View { get; private set; } = view;

    public string Kind { get; } = GuiChildReconciler.GetKind(view);

    public abstract Control Control { get; }

    protected GuiSession Session { get; } = session;

    protected bool IsDisposed { get; private set; }

    public static GuiNode Create(GuiView view, GuiSession session)
    {
        GuiNode node = view switch
        {
            TextGuiView => new TextNode(view, session),
            ButtonGuiView => new ButtonNode(view, session),
            StackGuiView => new StackNode(view, session),
            PaddingGuiView => new PaddingNode(view, session),
            ScrollGuiView => new ScrollNode(view, session),
            TextFieldGuiView => new TextFieldNode(view, session),
            CheckboxGuiView => new CheckboxNode(view, session),
            SelectGuiView => new SelectNode(view, session),
            SliderGuiView => new SliderNode(view, session),
            TableGuiView => new TableNode(view, session),
            _ => throw new GuiException($"Gui.Run: 不支持的视图类型 {view.GetType().Name}")
        };
        node.Apply(view);
        return node;
    }

    public void Update(GuiView view)
    {
        View = view;
        Apply(view);
    }

    public virtual void Dispose() => IsDisposed = true;

    /// <summary>把视图描述写入控件；首次创建与后续更新共用</summary>
    protected abstract void Apply(GuiView view);
}

/// <summary>
/// 与状态双向同步的控件节点
/// </summary>
internal abstract class BoundNode(GuiView view, GuiSession session) : GuiNode(view, session)
{
    private bool _applying;

    protected GuiBinding Binding => View.ValueBinding!;

    /// <summary>程序写入控件；期间控件自身的变更事件不会写回状态，避免形成循环</summary>
    protected void ApplyQuietly(Action action)
    {
        _applying = true;
        try
        {
            action();
        }
        finally
        {
            _applying = false;
        }
    }

    /// <summary>用户操作后写回状态；相同的值由状态自身忽略</summary>
    protected void WriteBack(object value)
    {
        if (!_applying && !IsDisposed)
        {
            Binding.Set(value);
        }
    }
}
