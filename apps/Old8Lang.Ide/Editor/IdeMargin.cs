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
    private static readonly IBrush TestPassedBrush = new SolidColorBrush(Color.Parse("#3FAE7A"));
    private static readonly IBrush TestFailedBrush = new SolidColorBrush(Color.Parse("#E04C4C"));
    private static readonly IBrush TestPendingBrush = new SolidColorBrush(Color.Parse("#6C9FE8"));
    private static readonly Pen PendingPen = new(BreakpointBrush, 1.4);
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);
    private const double BreakpointColumnWidth = 16;
    private const double TestColumnWidth = 16;
    private int _lastTipLine = -1;
    private ContextMenu? _testMenu;

    public Func<int, (BreakpointState State, string? Message)?>? BreakpointLookup { get; set; }
    public Func<int, bool>? CanToggleBreakpoint { get; set; }
    public Func<int, Task>? BreakpointToggleAsync { get; set; }
    public Func<int, ProjectScriptEntry?>? ScriptLookup { get; set; }
    public Func<ProjectScriptEntry, Task>? RunScriptAsync { get; set; }
    public Func<int, IReadOnlyList<TestCaseRowViewModel>>? TestLookup { get; set; }
    public Func<TestCaseRowViewModel, Task>? RunTestCaseAsync { get; set; }
    public Func<TestCaseRowViewModel, Task>? DebugTestCaseAsync { get; set; }
    public Func<TestCaseRowViewModel, Task>? JumpToTestCaseAsync { get; set; }

    protected override Size MeasureOverride(Size availableSize) => new(BreakpointColumnWidth + TestColumnWidth, 0);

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

        var centerX = BreakpointColumnWidth / 2;
        var testCenterX = BreakpointColumnWidth + TestColumnWidth / 2;
        foreach (var visualLine in textView.VisualLines)
        {
            var lineNumber = visualLine.FirstDocumentLine.LineNumber;
            var breakpoint = BreakpointLookup?.Invoke(lineNumber);
            var script = ScriptLookup?.Invoke(lineNumber);
            var tests = TestLookup?.Invoke(lineNumber) ?? [];
            if (breakpoint is null && script is null && tests.Count == 0)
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

            if (tests.Count > 0)
            {
                DrawTestMarker(drawingContext, new Point(testCenterX, y), tests);
            }
        }
    }

    private static void DrawTestMarker(DrawingContext drawingContext, Point center, IReadOnlyList<TestCaseRowViewModel> tests)
    {
        var status = tests.Any(t => string.Equals(t.Status, "failed", StringComparison.Ordinal) ||
                                    string.Equals(t.Status, "未完成", StringComparison.Ordinal) ||
                                    string.Equals(t.Status, "脚本失败", StringComparison.Ordinal))
            ? "failed"
            : tests.All(t => string.Equals(t.Status, "passed", StringComparison.Ordinal))
                ? "passed"
                : "pending";
        var brush = status switch
        {
            "failed" => TestFailedBrush,
            "passed" => TestPassedBrush,
            _ => TestPendingBrush
        };
        drawingContext.DrawRectangle(brush, null, new Rect(center.X - 3.6, center.Y - 3.6, 7.2, 7.2));
        if (tests.Count > 1)
        {
            drawingContext.DrawRectangle(null, new Pen(Brushes.White, 0.9),
                new Rect(center.X - 4.8, center.Y - 4.8, 9.6, 9.6));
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
        var tests = TestLookup?.Invoke(line.Value) ?? [];
        var canToggle = CanToggleBreakpoint?.Invoke(line.Value) == true;
        Cursor = script is not null || canToggle || tests.Count > 0 ? HandCursor : Cursor.Default;

        string? tip = script is not null
            ? $"{script.DisplayLabel}\n{script.MaskedCommand}" +
              (script.IsEnvironmentScript ? "\n当前 CLI 不合并执行环境内脚本" : "\n点击运行 old8lang run " + script.Name)
            : tests.Count > 0
                ? string.Join("\n", tests.Select(t => $"用例：{t.Suite} › {t.Name}（{t.Status}）")) +
                  "\n点击运行；右键选择运行/调试/定位"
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
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsRightButtonPressed)
        {
            return;
        }

        var line = GetLine(e);
        if (line is null)
        {
            return;
        }

        var tests = TestLookup?.Invoke(line.Value) ?? [];
        if (tests.Count > 0 && e.GetPosition(this).X >= BreakpointColumnWidth)
        {
            e.Handled = true;
            if (point.Properties.IsRightButtonPressed)
            {
                ShowTestMenu(tests);
            }
            else
            {
                _ = RunTestCaseAsync?.Invoke(tests[0]);
            }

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

    private void ShowTestMenu(IReadOnlyList<TestCaseRowViewModel> tests)
    {
        _testMenu?.Close();
        var menu = new ContextMenu();
        foreach (var test in tests)
        {
            var item = new MenuItem { Header = $"运行 {test.Suite} › {test.Name}（{test.Status}）" };
            item.Click += (_, _) => _ = RunTestCaseAsync?.Invoke(test);
            menu.Items.Add(item);
            var debug = new MenuItem { Header = $"调试 {test.Suite} › {test.Name}" };
            debug.Click += (_, _) => _ = DebugTestCaseAsync?.Invoke(test);
            menu.Items.Add(debug);
            var jump = new MenuItem { Header = $"定位 {test.Suite} › {test.Name}" };
            jump.Click += (_, _) => _ = JumpToTestCaseAsync?.Invoke(test);
            menu.Items.Add(jump);
            if (!ReferenceEquals(test, tests[^1]))
            {
                menu.Items.Add(new Separator());
            }
        }

        _testMenu = menu;
        menu.Open(this);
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
