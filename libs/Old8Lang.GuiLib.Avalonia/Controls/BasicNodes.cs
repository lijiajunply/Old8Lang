using Avalonia.Controls;
using Avalonia.Media;

namespace Old8Lang.GuiLib.Avalonia.Controls;

internal sealed class TextNode(GuiView view, GuiSession session) : GuiNode(view, session)
{
    private readonly TextBlock _block = new() { TextWrapping = TextWrapping.Wrap };

    public override Control Control => _block;

    protected override void Apply(GuiView view)
    {
        var text = (TextGuiView)view;
        _block.Text = text.Text;
        _block.FontSize = text.FontSizeValue ?? 14;
    }
}

internal sealed class ButtonNode : GuiNode
{
    private readonly Button _button = new();
    private readonly GuiButtonRunner _runner = new();

    public ButtonNode(GuiView view, GuiSession session) : base(view, session)
    {
        _button.Click += (_, _) =>
        {
            if (!IsDisposed)
            {
                _runner.Click(Session, (ButtonGuiView)View);
            }
        };
    }

    public override Control Control => _button;

    protected override void Apply(GuiView view) => _button.Content = ((ButtonGuiView)view).Label;
}

internal sealed class TextFieldNode : BoundNode
{
    private readonly TextBox _box = new();
    private string? _pendingText;

    public TextFieldNode(GuiView view, GuiSession session) : base(view, session)
    {
        _box.TextChanged += (_, _) =>
        {
            var text = _box.Text ?? string.Empty;
            if (!IsDisposed && !string.Equals((string)Binding.Get(), text, StringComparison.Ordinal))
            {
                _pendingText = null;
                WriteBack(text);
            }
        };
        _box.LostFocus += (_, _) =>
        {
            if (_pendingText is { } target)
            {
                _pendingText = null;
                ApplyText(target);
            }
        };
    }

    public override Control Control => _box;

    protected override void Apply(GuiView view)
    {
        _box.PlaceholderText = ((TextFieldGuiView)view).Hint;
        var target = (string)Binding.Get();
        if (string.Equals(_box.Text ?? string.Empty, target, StringComparison.Ordinal))
        {
            _pendingText = null;
        }
        else if (_box.IsFocused)
        {
            // 输入法组合期间若从外部写入，先延后到失焦/提交后再对齐，避免打断组合。
            _pendingText = target;
        }
        else
        {
            ApplyText(target);
        }
    }

    private void ApplyText(string target)
    {
        if (string.Equals(_box.Text ?? string.Empty, target, StringComparison.Ordinal))
        {
            return;
        }

        var selectionStart = _box.SelectionStart;
        var selectionEnd = _box.SelectionEnd;
        var caret = _box.CaretIndex;
        ApplyQuietly(() =>
        {
            _box.Text = target;
            _box.SelectionStart = Math.Min(selectionStart, target.Length);
            _box.SelectionEnd = Math.Min(selectionEnd, target.Length);
            _box.CaretIndex = Math.Min(caret, target.Length);
        });
    }
}
