using Avalonia;
using Old8Lang.Ide.Models;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Editor;

public sealed record IdeBreakpointMarker(
    BreakpointState State,
    bool Enabled,
    string? Message,
    int? ActualLine = null,
    string? FilePath = null,
    string? Condition = null,
    string? HitCondition = null,
    string? LogMessage = null);

/// <summary>
/// 行号旁的动作边栏：Old8 源码显示断点（空心待验证 / 实心已绑定 / 警告被拒绝），
/// 项目配置显示脚本行旁的运行按钮。鼠标点击与 F9 走同一断点切换命令。
/// </summary>
public sealed class IdeMargin : AbstractMargin
{
    private readonly Cursor _handCursor = new(StandardCursorType.Hand);
    private const double BreakpointColumnWidth = 18;
    private const double TestColumnWidth = 16;
    private int _lastTipLine = -1;
    private int? _previewLine;
    private ContextMenu? _testMenu;
    private ContextMenu? _breakpointMenu;

    public IdeMargin()
    {
        AutomationProperties.SetName(this, "断点与测试边栏");
    }

    /// <summary>高对比模式下加粗边栏形状描边（颜色仍来自主题资源）。</summary>
    public bool IsHighContrast { get; set; }

    public Func<int, IdeBreakpointMarker?>? BreakpointLookup { get; set; }
    public Func<int, bool>? CanToggleBreakpoint { get; set; }
    public Func<int, Task>? BreakpointToggleAsync { get; set; }
    public Func<int, bool, Task>? BreakpointEnabledChangedAsync { get; set; }
    public Action? ShowBreakpointsRequested { get; set; }
    public Func<int, ProjectScriptEntry?>? ScriptLookup { get; set; }
    public Func<ProjectScriptEntry, Task>? RunScriptAsync { get; set; }
    public Func<int, IReadOnlyList<TestCaseRowViewModel>>? TestLookup { get; set; }
    public Func<TestCaseRowViewModel, Task>? RunTestCaseAsync { get; set; }
    public Func<TestCaseRowViewModel, Task>? DebugTestCaseAsync { get; set; }
    public Func<TestCaseRowViewModel, Task>? JumpToTestCaseAsync { get; set; }

    private IBrush ResolveBrush(string resourceKey, Color fallback)
    {
        if (Application.Current is { } application &&
            application.TryFindResource(resourceKey, ActualThemeVariant, out var value) &&
            value is IBrush brush)
        {
            return brush;
        }

        return new SolidColorBrush(fallback);
    }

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

    private void OnVisualLinesChanged(object? sender, EventArgs e)
    {
        _previewLine = null;
        InvalidateVisual();
    }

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
        var breakpointBrush = ResolveBrush("Status.Error", Color.Parse("#F75464"));
        var logpointBrush = ResolveBrush("Debug.Logpoint", Color.Parse("#E09145"));
        var rejectedBrush = ResolveBrush("Status.Warning", Color.Parse("#E0A53C"));
        var runBrush = ResolveBrush("Status.Success", Color.Parse("#57965C"));
        var disabledBrush = ResolveBrush("Text.Disabled", Color.Parse("#77777D"));
        var testPendingBrush = ResolveBrush("Accent", Color.Parse("#3574F0"));
        var strokeWidth = IsHighContrast ? 2.2 : 1.4;
        var pendingPen = new Pen(breakpointBrush, strokeWidth);
        var disabledPen = new Pen(disabledBrush, strokeWidth);
        var conditionInnerPen = new Pen(ResolveBrush("Surface.Editor", Colors.White), 1.3);
        var testBorderPen = new Pen(ResolveBrush("Surface.Editor", Colors.White), IsHighContrast ? 1.6 : 0.9);
        foreach (var visualLine in textView.VisualLines)
        {
            var lineNumber = visualLine.FirstDocumentLine.LineNumber;
            var breakpoint = BreakpointLookup?.Invoke(lineNumber);
            var script = ScriptLookup?.Invoke(lineNumber);
            var tests = TestLookup?.Invoke(lineNumber) ?? [];
            if (breakpoint is null && script is null && tests.Count == 0 && _previewLine != lineNumber)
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
                if (!state.Enabled)
                {
                    drawingContext.DrawEllipse(null, disabledPen, center, 4.2, 4.2);
                }
                else
                {
                    switch (state.State)
                    {
                        case BreakpointState.Verified when !string.IsNullOrWhiteSpace(state.LogMessage):
                            DrawDiamond(drawingContext, center, logpointBrush, IsHighContrast);
                            break;
                        case BreakpointState.Verified when !string.IsNullOrWhiteSpace(state.Condition) || !string.IsNullOrWhiteSpace(state.HitCondition):
                            drawingContext.DrawEllipse(breakpointBrush, null, center, 4.8, 4.8);
                            drawingContext.DrawEllipse(null, conditionInnerPen, center, 2.2, 2.2);
                            break;
                        case BreakpointState.Verified:
                            drawingContext.DrawEllipse(breakpointBrush, null, center, 4.6, 4.6);
                            break;
                        case BreakpointState.Rejected:
                            DrawDiamond(drawingContext, center, rejectedBrush, IsHighContrast);
                            break;
                        default:
                            drawingContext.DrawEllipse(null, pendingPen, center, 4.2, 4.2);
                            break;
                    }
                }
            }
            else if (_previewLine == lineNumber && script is null)
            {
                drawingContext.DrawEllipse(null, pendingPen, center, 4.2, 4.2);
            }

            if (script is not null)
            {
                DrawPlayGlyph(drawingContext, new Point(centerX, y), runBrush);
            }

            if (tests.Count > 0)
            {
                DrawTestMarker(
                    drawingContext,
                    new Point(testCenterX, y),
                    tests,
                    runBrush,
                    breakpointBrush,
                    testPendingBrush,
                    testBorderPen);
            }
        }
    }

    private static void DrawTestMarker(
        DrawingContext drawingContext,
        Point center,
        IReadOnlyList<TestCaseRowViewModel> tests,
        IBrush passedBrush,
        IBrush failedBrush,
        IBrush pendingBrush,
        Pen borderPen)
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
            "failed" => failedBrush,
            "passed" => passedBrush,
            _ => pendingBrush
        };
        drawingContext.DrawRectangle(brush, null, new Rect(center.X - 3.6, center.Y - 3.6, 7.2, 7.2));
        if (tests.Count > 1)
        {
            drawingContext.DrawRectangle(null, borderPen,
                new Rect(center.X - 4.8, center.Y - 4.8, 9.6, 9.6));
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        HandlePointerMoved(e);
    }

    public void HandlePointerMoved(PointerEventArgs e)
    {
        var line = GetLine(e);
        var inBreakpointColumn = e.GetPosition(this).X < BreakpointColumnWidth;
        var preview = inBreakpointColumn && line is not null &&
                      BreakpointLookup?.Invoke(line.Value) is null &&
                      ScriptLookup?.Invoke(line.Value) is null &&
                      CanToggleBreakpoint?.Invoke(line.Value) == true ? line : null;
        if (_previewLine != preview)
        {
            _previewLine = preview;
            InvalidateVisual();
        }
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
        Cursor = inBreakpointColumn
            ? script is not null || canToggle ? _handCursor : Cursor.Default
            : tests.Count > 0 ? _handCursor : Cursor.Default;

        string? tip = !inBreakpointColumn
            ? tests.Count > 0
                ? string.Join("\n", tests.Select(t => $"用例：{t.Suite} › {t.Name}（{t.Status}）")) +
                  "\n点击运行；右键选择运行/调试/定位"
                : null
            : script is not null
            ? $"{script.DisplayLabel}\n{script.MaskedCommand}" +
              (script.IsEnvironmentScript ? "\n当前 CLI 不合并执行环境内脚本" : "\n点击运行 old8lang run " + script.Name)
            : breakpoint is not null
                    ? DescribeBreakpointTip(breakpoint, line.Value)
                    : canToggle
                        ? $"第 {line.Value} 行：点击设置断点（F9）"
                        : null;

        UpdateTip(tip, line.Value);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        HandlePointerExited();
    }

    public void HandlePointerExited()
    {
        if (_previewLine is null && _lastTipLine == -1)
        {
            return;
        }

        _previewLine = null;
        InvalidateVisual();
        UpdateTip(null, -1);
        Cursor = Cursor.Default;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        HandlePointerPressed(e);
    }

    public void HandlePointerPressed(PointerPressedEventArgs e)
    {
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
        if (e.GetPosition(this).X >= BreakpointColumnWidth)
        {
            e.Handled = true;
            if (tests.Count == 0) return;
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

        // 右键不能触发运行或切换；测试列的上下文菜单在上方处理。
        if (point.Properties.IsRightButtonPressed)
        {
            e.Handled = true;
            ShowBreakpointMenu(line.Value);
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
        if (textView is null || !textView.VisualLinesValid)
        {
            return null;
        }

        // 按渲染时使用的可视行纵坐标命中，避免边栏的负 X 和文末空白映射到错误行。
        var y = e.GetPosition(this).Y + textView.VerticalOffset;
        foreach (var visualLine in textView.VisualLines)
        {
            if (y >= visualLine.VisualTop && y < visualLine.VisualTop + visualLine.Height)
                return visualLine.FirstDocumentLine.LineNumber;
        }
        return null;
    }

    private void UpdateTip(string? tip, int line)
    {
        if (line == _lastTipLine && tip is null)
        {
            return;
        }

        _lastTipLine = line;
        ToolTip.SetTip(this, tip);
        AutomationProperties.SetName(this, string.IsNullOrWhiteSpace(tip) ? "断点与测试边栏" : tip.Replace('\n', ' '));
    }

    public void CloseMenus()
    {
        _testMenu?.Close();
        _breakpointMenu?.Close();
    }

    private void ShowTestMenu(IReadOnlyList<TestCaseRowViewModel> tests)
    {
        _breakpointMenu?.Close();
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

    private void ShowBreakpointMenu(int line)
    {
        _testMenu?.Close();
        _breakpointMenu?.Close();
        var breakpoint = BreakpointLookup?.Invoke(line);
        var canToggle = CanToggleBreakpoint?.Invoke(line) == true;
        var items = BreakpointMarginMenuModel.Build(breakpoint is not null, breakpoint?.Enabled == true, canToggle);
        if (items.Count == 0)
        {
            return;
        }

        var menu = new ContextMenu();
        foreach (var item in items)
        {
            var menuItem = new MenuItem { Header = item.Header };
            switch (item.Action)
            {
                case BreakpointMarginAction.TogglePresence:
                    menuItem.Click += (_, _) => _ = BreakpointToggleAsync?.Invoke(line);
                    break;
                case BreakpointMarginAction.ToggleEnabled:
                    menuItem.Click += (_, _) =>
                        _ = BreakpointEnabledChangedAsync?.Invoke(line, breakpoint?.Enabled != true);
                    break;
                case BreakpointMarginAction.ShowAll:
                    menuItem.Click += (_, _) => ShowBreakpointsRequested?.Invoke();
                    break;
            }

            menu.Items.Add(menuItem);
        }

        _breakpointMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_breakpointMenu, menu))
            {
                _breakpointMenu = null;
            }
        };
        menu.Open(this);
    }

    private static string DescribeBreakpointTip(IdeBreakpointMarker breakpoint, int line)
    {
        var state = breakpoint.Enabled ? DescribeState(breakpoint.State) : "已禁用";
        var file = string.IsNullOrWhiteSpace(breakpoint.FilePath)
            ? ""
            : $"{Path.GetFileName(breakpoint.FilePath)} · ";
        var tip = $"断点：{file}第 {line} 行（{state}）";
        if (breakpoint.ActualLine is { } actualLine && actualLine != line)
        {
            tip += $"\n绑定到第 {actualLine} 行";
        }

        if (!string.IsNullOrWhiteSpace(breakpoint.Message))
        {
            tip += $"\n{breakpoint.Message}";
        }

        return tip + "\n单击切换；右键打开操作（F9 切换光标行）";
    }

    private static string DescribeState(BreakpointState state) => state switch
    {
        BreakpointState.Verified => "已绑定",
        BreakpointState.Rejected => "适配器拒绝",
        _ => "待验证"
    };

    private static void DrawDiamond(DrawingContext context, Point center, IBrush brush, bool highContrast)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(center.X, center.Y - 5));
            ctx.LineTo(new Point(center.X + 4.5, center.Y));
            ctx.LineTo(new Point(center.X, center.Y + 5));
            ctx.LineTo(new Point(center.X - 4.5, center.Y));
            ctx.EndFigure(true);
        }

        context.DrawGeometry(brush, highContrast ? new Pen(brush, 1.2) : null, geometry);
    }

    private static void DrawPlayGlyph(DrawingContext context, Point center, IBrush brush)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(center.X - 2.6, center.Y - 4));
            ctx.LineTo(new Point(center.X + 4, center.Y));
            ctx.LineTo(new Point(center.X - 2.6, center.Y + 4));
            ctx.EndFigure(true);
        }

        context.DrawGeometry(brush, null, geometry);
    }
}
