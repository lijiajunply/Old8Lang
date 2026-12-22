using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Ide.Services;

namespace Old8Lang.Ide.Controls;

/// <summary>
/// 全响应式内存堆面积折线图与 GC 事件时间轴控件（自动适应容器尺寸，叠加 GC 竖线标记）。
/// </summary>
public sealed class MemoryGcTimelineControl : Control
{
    private IReadOnlyList<MemorySampleDto> _samples = [];
    private IReadOnlyList<GcEventDto> _gcEvents = [];

    public void SetTimeline(IReadOnlyList<MemorySampleDto> samples, IReadOnlyList<GcEventDto> gcEvents)
    {
        _samples = samples;
        _gcEvents = gcEvents;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width < 40 || height < 40) return;

        var bg = ThemeResourceResolver.ResolveBrush("Surface.Editor", "#1E1F22", this);
        var borderBrush = ThemeResourceResolver.ResolveBrush("Border.Subtle", "#292B30", this);
        var mutedBrush = ThemeResourceResolver.ResolveBrush("Text.Muted", "#747882", this);
        var lineBrush = ThemeResourceResolver.ResolveBrush("Profiler.AllocSeries", "#9B72CF", this);
        var gcBrush = ThemeResourceResolver.ResolveBrush("Profiler.GcMarker", "#E0A53C", this);

        context.FillRectangle(bg, new Rect(0, 0, width, height));

        if (_samples.Count < 2)
        {
            var empty = new FormattedText(
                "未采集到足够内存时间轴样本（需至少 2 个采样点）",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                Typeface.Default,
                12,
                mutedBrush);
            context.DrawText(empty, new Point(16, 16));
            return;
        }

        const double padLeft = 62;
        const double padRight = 14;
        const double padTop = 12;
        const double padBottom = 22;
        var plotW = Math.Max(10, width - padLeft - padRight);
        var plotH = Math.Max(10, height - padTop - padBottom);
        var maxBytes = Math.Max(1L, _samples.Max(s => s.ManagedBytes));
        var maxElapsed = Math.Max(1.0, _samples.Max(s => s.ElapsedMs));

        // 水平网格与 Y 轴刻度
        var gridPen = new Pen(borderBrush, 1);
        for (var i = 0; i <= 3; i++)
        {
            var ratio = i / 3.0;
            var y = padTop + plotH * (1 - ratio);
            context.DrawLine(gridPen, new Point(padLeft, y), new Point(padLeft + plotW, y));
            var tickText = new FormattedText(
                ProfilerReportParser.FormatBytes((long)(maxBytes * ratio)),
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                Typeface.Default,
                10,
                mutedBrush);
            context.DrawText(tickText, new Point(4, y - 6));
        }

        // 堆面积折线
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            for (var i = 0; i < _samples.Count; i++)
            {
                var x = padLeft + (double)i / (_samples.Count - 1) * plotW;
                var y = padTop + plotH * (1 - (double)_samples[i].ManagedBytes / maxBytes);
                if (i == 0) g.BeginFigure(new Point(x, y), false);
                else g.LineTo(new Point(x, y));
            }

            g.EndFigure(false);
        }

        context.DrawGeometry(null, new Pen(lineBrush, 2), geometry);

        // GC 竖向事件线
        var gcPen = new Pen(gcBrush, 1.5, DashStyle.Dash);
        foreach (var gc in _gcEvents)
        {
            var ratio = Math.Clamp(gc.ElapsedMs / maxElapsed, 0, 1);
            var x = padLeft + ratio * plotW;
            context.DrawLine(gcPen, new Point(x, padTop), new Point(x, padTop + plotH));
            var label = new FormattedText(
                $"G{gc.Generation}",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                Typeface.Default,
                10,
                gcBrush);
            context.DrawText(label, new Point(Math.Min(x + 2, width - 24), padTop));
        }
    }
}
