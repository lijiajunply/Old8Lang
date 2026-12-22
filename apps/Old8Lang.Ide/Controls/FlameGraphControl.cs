using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Ide.Services;

namespace Old8Lang.Ide.Controls;

public enum ProfilerMetricKind
{
    CpuTime,
    Allocations
}

/// <summary>
/// 全响应式原生自绘火焰图 / 冰柱图控件：
/// 支持冰柱图（自顶向下）/ 火焰图（自底向上）切换、CPU/Alloc 维度切换、单击缩放聚焦、搜索高亮与双击跨文件跳转。
/// </summary>
public sealed class FlameGraphControl : Control
{
    private sealed record FrameRect(Rect Bounds, CallTreeNodeDto Node, double SelfRatio, bool IsSearchMatch);

    private readonly List<FrameRect> _renderedFrames = [];
    private IReadOnlyList<CallTreeNodeDto> _nodes = [];
    private int _focusedNodeId;
    private FrameRect? _hoveredFrame;

    public event Action<CallTreeNodeDto>? FrameDoubleClicked;
    public event Action<CallTreeNodeDto?>? FocusedFrameChanged;

    public bool IsIcicleMode
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    } = true;

    public ProfilerMetricKind MetricKind
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    } = ProfilerMetricKind.CpuTime;

    public string SearchFilter
    {
        get;
        set
        {
            field = value ?? "";
            InvalidateVisual();
        }
    } = "";

    public void SetCallTree(IReadOnlyList<CallTreeNodeDto> nodes)
    {
        _nodes = nodes;
        _focusedNodeId = 0;
        _hoveredFrame = null;
        InvalidateVisual();
    }

    public void ResetZoom()
    {
        _focusedNodeId = 0;
        FocusedFrameChanged?.Invoke(null);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pt = e.GetPosition(this);
        var hit = _renderedFrames.FirstOrDefault(f => f.Bounds.Contains(pt));
        if (!Equals(hit, _hoveredFrame))
        {
            _hoveredFrame = hit;
            if (hit is not null)
            {
                var n = hit.Node;
                var loc = string.IsNullOrWhiteSpace(n.SourceFile) ? "" : $"\n{Path.GetFileName(n.SourceFile)}:{n.Line}";
                ToolTip.SetTip(this,
                    $"{n.FunctionName}{loc}\nTotal: {n.TotalTimeMs:0.00} ms · Self: {n.SelfTimeMs:0.00} ms\nCalls: {n.CallCount} · Alloc: {ProfilerReportParser.FormatBytes(n.TotalAllocatedBytes)}");
            }
            else
            {
                ToolTip.SetTip(this, null);
            }

            InvalidateVisual();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pt = e.GetPosition(this);
        var hit = _renderedFrames.FirstOrDefault(f => f.Bounds.Contains(pt));
        if (hit is null) return;

        if (e.ClickCount >= 2)
        {
            FrameDoubleClicked?.Invoke(hit.Node);
            return;
        }

        _focusedNodeId = hit.Node.Id;
        FocusedFrameChanged?.Invoke(hit.Node);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        _renderedFrames.Clear();

        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width < 20 || height < 20) return;

        var bg = ThemeResourceResolver.ResolveBrush("Surface.Editor", "#1E1F22", this);
        var textPrimary = ThemeResourceResolver.ResolveBrush("Text.Primary", "#DFE1E5", this);
        var textMuted = ThemeResourceResolver.ResolveBrush("Text.Muted", "#747882", this);
        context.FillRectangle(bg, new Rect(0, 0, width, height));

        if (_nodes.Count == 0)
        {
            var empty = new FormattedText(
                "暂无调用栈数据（使用 --perf-detailed 采集后显示火焰图）",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                Typeface.Default,
                12,
                textMuted);
            context.DrawText(empty, new Point(16, 16));
            return;
        }

        var byParent = _nodes.GroupBy(n => n.ParentId).ToDictionary(g => g.Key, g => g.ToList());
        List<CallTreeNodeDto> roots = _focusedNodeId > 0
            ? [.. _nodes.Where(n => n.Id == _focusedNodeId)]
            : byParent.GetValueOrDefault(0) ?? [.. _nodes.Take(1)];

        var totalMetric = Math.Max(0.0001, roots.Sum(GetMetric));
        const double rowHeight = 22;
        const double rowGap = 2;

        var coldBrush = ThemeResourceResolver.ResolveBrush("Profiler.HeatCold", "#2E6A9E", this);
        var warmBrush = ThemeResourceResolver.ResolveBrush("Profiler.HeatWarm", "#C98A2C", this);
        var hotBrush = ThemeResourceResolver.ResolveBrush("Profiler.HeatHot", "#D65745", this);
        var allocBrush = ThemeResourceResolver.ResolveBrush("Profiler.AllocSeries", "#9B72CF", this);
        var borderPen = new Pen(ThemeResourceResolver.ResolveBrush("Surface.Editor", "#1E1F22", this), 1);
        var hoverPen = new Pen(ThemeResourceResolver.ResolveBrush("Border.Focus", "#3574F0", this), 1.5);

        void LayoutLevel(List<CallTreeNodeDto> levelNodes, int depth, double startX, double availableWidth)
        {
            var y = IsIcicleMode
                ? 6 + depth * (rowHeight + rowGap)
                : height - 6 - (depth + 1) * (rowHeight + rowGap);
            if (y < 0 || y + rowHeight > height) return;

            var x = startX;
            var levelTotal = Math.Max(0.0001, levelNodes.Sum(GetMetric));
            foreach (var node in levelNodes)
            {
                var nodeMetric = GetMetric(node);
                var w = availableWidth * (nodeMetric / levelTotal);
                if (w < 2.0)
                {
                    x += w;
                    continue;
                }

                var rect = new Rect(x, y, Math.Max(1, w - 1), rowHeight);
                var selfRatio = GetSelfMetric(node) / totalMetric;
                var isMatch = !string.IsNullOrWhiteSpace(SearchFilter)
                    && node.FunctionName.Contains(SearchFilter, StringComparison.OrdinalIgnoreCase);

                var fill = MetricKind == ProfilerMetricKind.Allocations
                    ? allocBrush
                    : selfRatio >= 0.20 ? hotBrush : selfRatio >= 0.05 ? warmBrush : coldBrush;

                var frame = new FrameRect(rect, node, selfRatio, isMatch);
                _renderedFrames.Add(frame);

                using (context.PushOpacity(string.IsNullOrWhiteSpace(SearchFilter) || isMatch ? 0.92 : 0.35))
                {
                    context.DrawRectangle(fill, Equals(_hoveredFrame?.Node.Id, node.Id) ? hoverPen : borderPen, rect, 3, 3);
                }

                if (rect.Width > 36)
                {
                    var label = $"{node.FunctionName} ({nodeMetric / totalMetric * 100:0.0}%)";
                    var ft = new FormattedText(
                        label,
                        CultureInfo.CurrentUICulture,
                        FlowDirection.LeftToRight,
                        Typeface.Default,
                        11,
                        textPrimary)
                    {
                        MaxTextWidth = Math.Max(10, rect.Width - 8),
                        MaxLineCount = 1,
                        Trimming = TextTrimming.CharacterEllipsis
                    };
                    context.DrawText(ft, new Point(rect.X + 4, rect.Y + 4));
                }

                if (byParent.TryGetValue(node.Id, out var children) && children.Count > 0)
                {
                    LayoutLevel(children, depth + 1, x, w);
                }

                x += w;
            }
        }

        LayoutLevel(roots, 0, 6, Math.Max(10, width - 12));
    }

    private double GetMetric(CallTreeNodeDto node)
        => MetricKind == ProfilerMetricKind.Allocations
            ? Math.Max(1.0, node.TotalAllocatedBytes)
            : Math.Max(0.0001, node.TotalTimeMs);

    private double GetSelfMetric(CallTreeNodeDto node)
        => MetricKind == ProfilerMetricKind.Allocations
            ? Math.Max(0.0, node.SelfAllocatedBytes)
            : Math.Max(0.0, node.SelfTimeMs);
}
