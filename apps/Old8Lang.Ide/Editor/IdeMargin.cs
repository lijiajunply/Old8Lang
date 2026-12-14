using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Editor;

/// <summary>
/// 行号旁的动作边栏：Old8 源码显示断点（空心待验证 / 实心已绑定 / 警告被拒绝），
/// 项目配置显示脚本行旁的运行按钮。鼠标点击与 F9 走同一断点切换命令。
/// </summary>
public sealed class IdeMargin : AbstractMargin
{
    private static readonly IBrush BreakpointBrush = new SolidColorBrush(Color.Parse("#E04C4C"));
    private static readonly IBrush RejectedBrush = new SolidColorBrush(Color.Parse("#E0A03C"));
    private static readonly IBrush RunBrush = new SolidColorBrush(Color.Parse("#3FAE7A"));
    private static readonly Pen PendingPen = new(BreakpointBrush, 1.4);
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);
    private int _lastTipLine = -1;

    public Func<int, (BreakpointState State, string? Message)?>? BreakpointLookup { get; set; }
    public Func<int, bool>? CanToggleBreakpoint { get; set; }
    public Func<int, Task>? BreakpointToggleAsync { get; set; }
    public Func<int, ProjectScriptEntry?>? ScriptLookup { get; set; }
    public Func<ProjectScriptEntry, Task>? RunScriptAsync { get; set; }

    protected override Size MeasureOverride(Size availableSize) => new(16, 0);

    protected override void OnTextViewChanged(TextView oldTextView, TextView newTextView)
    {
        base.OnTextViewChanged(oldTextView, newTextView);
        if (oldTextView is not null)
        {
            oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
        }

        if (newTextView is not null)
        {
            newTextView.VisualLinesChanged += OnVisualLinesChanged;
        }
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext drawingContext)
    {
        base.Render(drawingContext);
        var textView = TextView;
        if (textView is null || !textView.VisualLinesValid)
        {
            return;
        }

        var centerX = Bounds.Width / 2;
        foreach (var visualLine in textView.VisualLines)
        {
            var lineNumber = visualLine.FirstDocumentLine.LineNumber;
            var breakpoint = BreakpointLookup?.Invoke(lineNumber);
            var script = ScriptLookup?.Invoke(lineNumber);
            if (breakpoint is null && script is null)
            {
                continue;
            }

            var y = visualLine.GetTextLineVisualYPosition(visualLine.TextLines[0], VisualYPosition.LineMiddle)
                    - textView.VerticalOffset;
            if (y < -8 || y > Bounds.Height + 8)
            {
                continue;
            }

            var center = new Point(centerX, y);
            if (breakpoint is { } state)
            {
                switch (state.State)
                {
                    case BreakpointState.Verified:
                        drawingContext.DrawEllipse(BreakpointBrush, null, center, 4.6, 4.6);
                        break;
                    case BreakpointState.Rejected:
                        DrawDiamond(drawingContext, center);
                        break;
                    default:
                        drawingContext.DrawEllipse(null, PendingPen, center, 4.2, 4.2);
                        break;
                }
            }

            if (script is not null)
            {
                DrawPlayGlyph(drawingContext, new Point(centerX, y));
            }
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var line = GetLine(e);
        if (line is null)
        {
            UpdateTip(null, -1);
            Cursor = Cursor.Default;
            return;
        }

        var script = ScriptLookup?.Invoke(line.Value);
        var breakpoint = BreakpointLookup?.Invoke(line.Value);
        var canToggle = CanToggleBreakpoint?.Invoke(line.Value) == true;
        Cursor = script is not null || canToggle ? HandCursor : Cursor.Default;

        string? tip = script is not null
            ? $"{script.DisplayLabel}\n{script.MaskedCommand}" +
              (script.IsEnvironmentScript ? "\n当前 CLI 不合并执行环境内脚本" : "\n点击运行 old8lang run " + script.Name)
            : breakpoint is not null
                ? $"断点：第 {line.Value} 行（{DescribeState(breakpoint.Value.State)}）" +
                  (string.IsNullOrWhiteSpace(breakpoint.Value.Message) ? "" : $"\n{breakpoint.Value.Message}")
                : canToggle
                    ? $"第 {line.Value} 行：点击设置断点（F9）"
                    : null;

        UpdateTip(tip, line.Value);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        UpdateTip(null, -1);
        Cursor = Cursor.Default;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        var line = GetLine(e);
        if (line is null)
        {
            return;
        }

        if (ScriptLookup?.Invoke(line.Value) is { } script)
        {
            e.Handled = true;
            _ = RunScriptAsync?.Invoke(script);
            return;
        }

        if (CanToggleBreakpoint?.Invoke(line.Value) == true && BreakpointToggleAsync is not null)
        {
            e.Handled = true;
            _ = BreakpointToggleAsync(line.Value);
        }
    }

    private int? GetLine(PointerEventArgs e)
    {
        var textView = TextView;
        if (textView is null)
        {
            return null;
        }

        // GetPosition 使用文档坐标，需叠加滚动偏移，滚动后点击才落在可见行上。
        var position = textView.GetPosition(e.GetPosition(textView) + textView.ScrollOffset);
        return position?.Line;
    }

    private void UpdateTip(string? tip, int line)
    {
        if (line == _lastTipLine && tip is null)
        {
            return;
        }

        _lastTipLine = line;
        ToolTip.SetTip(this, tip);
    }

    private static string DescribeState(BreakpointState state) => state switch
    {
        BreakpointState.Verified => "已绑定",
        BreakpointState.Rejected => "适配器拒绝",
        _ => "待验证"
    };

    private static void DrawDiamond(DrawingContext context, Point center)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(center.X, center.Y - 5), true);
            ctx.LineTo(new Point(center.X + 4.5, center.Y));
            ctx.LineTo(new Point(center.X, center.Y + 5));
            ctx.LineTo(new Point(center.X - 4.5, center.Y));
            ctx.EndFigure(true);
        }

        context.DrawGeometry(RejectedBrush, null, geometry);
    }

    private static void DrawPlayGlyph(DrawingContext context, Point center)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(center.X - 2.6, center.Y - 4), true);
            ctx.LineTo(new Point(center.X + 4, center.Y));
            ctx.LineTo(new Point(center.X - 2.6, center.Y + 4));
            ctx.EndFigure(true);
        }

        context.DrawGeometry(RunBrush, null, geometry);
    }
}
