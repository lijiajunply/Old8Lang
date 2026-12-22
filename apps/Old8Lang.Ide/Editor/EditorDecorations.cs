using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Services;

namespace Old8Lang.Ide.Editor;

/// <summary>
/// 在 AvaloniaEdit 上绘制诊断波浪线、调试暂停当前行/历史帧高亮、断点行标记、文档符号高亮与性能热力边条。
/// 所有画刷均动态解析 JetBrains New UI 语义令牌，确保深色/浅色/高对比度主题一致。
/// </summary>
public sealed class EditorOverlayRenderer : IBackgroundRenderer
{
    public IReadOnlyList<LspDiagnostic> Diagnostics { get; set; } = [];
    public IReadOnlyList<LspDocumentHighlight> Highlights { get; set; } = [];
    public HashSet<int> BreakpointLines { get; set; } = [];
    public int? DebugStoppedLine { get; set; }
    public bool IsViewingHistoryFrame { get; set; }
    public IReadOnlyDictionary<int, double> ProfilerLineHeatRatios { get; set; } = new Dictionary<int, double>();

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (textView.Document is null || !textView.VisualLinesValid) return;

        var doc = textView.Document;
        var errorBrush = ThemeResourceResolver.ResolveBrush("Status.Error", "#F75464", textView);
        var warningBrush = ThemeResourceResolver.ResolveBrush("Status.Warning", "#E0A53C", textView);
        var infoBrush = ThemeResourceResolver.ResolveBrush("Status.Info", "#548AF7", textView);
        var stoppedBrush = ThemeResourceResolver.ResolveBrush(
            IsViewingHistoryFrame ? "Debug.HistoryFrameBg" : "Debug.CurrentFrameBg",
            IsViewingHistoryFrame ? "#1F3047" : "#3B341E",
            textView);
        var breakpointBrush = ThemeResourceResolver.ResolveBrush("Debug.BreakpointLineBg", "#29DB5C5C", textView);
        var highlightBrush = ThemeResourceResolver.ResolveBrush("Editor.SymbolHighlightBg", "#2D3B55", textView);

        var errorPen = new Pen(errorBrush, 1.6);
        var warningPen = new Pen(warningBrush, 1.4);
        var infoPen = new Pen(infoBrush, 1.2);

        // 1. 断点行背景、调试暂停当前/历史帧高亮与性能热力边条
        foreach (var visualLine in textView.VisualLines)
        {
            var lineNum = visualLine.FirstDocumentLine.LineNumber;
            var y = visualLine.VisualTop - textView.ScrollOffset.Y;
            if (DebugStoppedLine == lineNum)
            {
                drawingContext.FillRectangle(stoppedBrush, new Rect(0, y, textView.Bounds.Width, visualLine.Height));
            }
            else if (BreakpointLines.Contains(lineNum))
            {
                drawingContext.FillRectangle(breakpointBrush, new Rect(0, y, textView.Bounds.Width, visualLine.Height));
            }

            if (ProfilerLineHeatRatios.TryGetValue(lineNum, out var ratio) && ratio > 0.001)
            {
                var heatKey = ratio >= 0.20 ? "Profiler.HeatHot" : ratio >= 0.05 ? "Profiler.HeatWarm" : "Profiler.HeatCold";
                var heatFallback = ratio >= 0.20 ? "#D65745" : ratio >= 0.05 ? "#C98A2C" : "#2E6A9E";
                var heatBrush = ThemeResourceResolver.ResolveBrush(heatKey, heatFallback, textView);
                drawingContext.FillRectangle(heatBrush, new Rect(0, y + 1, 3, Math.Max(2, visualLine.Height - 2)));
            }
        }

        // 2. 文档高亮
        foreach (var h in Highlights)
        {
            DrawRangeFill(textView, doc, drawingContext, h.Range, highlightBrush);
        }

        // 3. 诊断下划线
        foreach (var d in Diagnostics.OrderByDescending(d => d.Severity ?? 1))
        {
            var pen = d.Severity switch
            {
                null or 1 => errorPen,
                2 => warningPen,
                _ => infoPen
            };
            DrawDiagnosticUnderline(textView, doc, drawingContext, d.Range, pen);
        }
    }

    private static void DrawRangeFill(TextView textView, TextDocument doc, DrawingContext ctx, LspRange range, IBrush brush)
    {
        var segment = TryCreateSegment(doc, range);
        if (segment is null) return;
        foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
        {
            ctx.FillRectangle(brush, rect);
        }
    }

    private static void DrawDiagnosticUnderline(TextView textView, TextDocument doc, DrawingContext ctx, LspRange range, IPen pen)
    {
        var segment = TryCreateSegment(doc, range);
        if (segment is null) return;
        if (segment.Length == 0)
        {
            var line = doc.GetLineByOffset(segment.StartOffset);
            if (textView.GetVisualLine(line.LineNumber) is null) return;
            var point = textView.GetVisualPosition(
                new AvaloniaEdit.TextViewPosition(line.LineNumber, segment.StartOffset - line.Offset + 1),
                VisualYPosition.LineBottom) - textView.ScrollOffset;
            DrawWave(ctx, pen, point.X, point.X + 9, point.Y);
            return;
        }

        foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
        {
            DrawWave(ctx, pen, rect.Left, rect.Right, rect.Bottom);
        }
    }

    private static void DrawWave(DrawingContext ctx, IPen pen, double left, double right, double bottom)
    {
        var end = Math.Max(left + 8, right);
        var wave = new StreamGeometry();
        using (var path = wave.Open())
        {
            path.BeginFigure(new Point(left, bottom - 1), false);
            var up = true;
            for (var x = left + 2; x < end + 2; x += 2)
            {
                path.LineTo(new Point(Math.Min(x, end), bottom - (up ? 3 : 1)));
                up = !up;
            }
            path.EndFigure(false);
        }
        ctx.DrawGeometry(null, pen, wave);
    }

    private static TextSegment TryCreateSegment(TextDocument doc, LspRange range)
    {
        var startLine = Math.Clamp(range.Start.Line + 1, 1, doc.LineCount);
        var endLine = Math.Clamp(range.End.Line + 1, 1, doc.LineCount);
        var startDocLine = doc.GetLineByNumber(startLine);
        var endDocLine = doc.GetLineByNumber(endLine);

        var startOffset = Math.Clamp(startDocLine.Offset + Math.Max(0, range.Start.Character), startDocLine.Offset, startDocLine.EndOffset);
        var endOffset = Math.Clamp(endDocLine.Offset + Math.Max(0, range.End.Character), endDocLine.Offset, endDocLine.EndOffset);
        if (endOffset <= startOffset)
        {
            endOffset = Math.Min(startDocLine.EndOffset, startOffset + 1);
        }

        return new TextSegment { StartOffset = startOffset, EndOffset = Math.Max(startOffset, endOffset) };
    }
}

public enum InlineHintKind
{
    Inlay,
    DebugValue,
    DebugChangedValue,
    ProfilerHeat
}

/// <summary>
/// 在行内渲染 LSP InlayHint、调试内联变量值（含单步变更高亮）与性能热力标签。
/// </summary>
public sealed class InlineHintElementGenerator : VisualLineElementGenerator
{
    public IReadOnlyList<(int Offset, string Label, bool IsDebugValue)> Hints { get; set; } = [];
    public IReadOnlyList<(int Offset, string Label, InlineHintKind Kind)> TypedHints { get; set; } = [];

    public override int GetFirstInterestedOffset(int startOffset)
    {
        var best = -1;
        foreach (var (offset, _, _) in Hints)
        {
            if (offset >= startOffset && (best < 0 || offset < best))
            {
                best = offset;
            }
        }

        foreach (var (offset, _, _) in TypedHints)
        {
            if (offset >= startOffset && (best < 0 || offset < best))
            {
                best = offset;
            }
        }

        return best;
    }

    public override VisualLineElement? ConstructElement(int offset)
    {
        var typedMatches = TypedHints
            .Where(h => h.Offset == offset && !string.IsNullOrWhiteSpace(h.Label))
            .ToList();
        if (typedMatches.Count > 0)
        {
            var primary = typedMatches[0];
            var combined = string.Join(" · ", typedMatches.Select(h => h.Label).Distinct(StringComparer.Ordinal));
            return new InlineHintTextElement(combined, primary.Kind);
        }

        var matches = Hints.Where(h => h.Offset == offset && !string.IsNullOrWhiteSpace(h.Label)).ToList();
        if (matches.Count == 0) return null;
        var debug = matches.FirstOrDefault(h => h.IsDebugValue);
        var label = debug.Label ?? string.Join(" · ", matches.Select(h => h.Label).Distinct(StringComparer.Ordinal));
        var kind = debug.Label is not null ? InlineHintKind.DebugValue : InlineHintKind.Inlay;

        return new InlineHintTextElement(label, kind);
    }

    private sealed class InlineHintTextElement : VisualLineElement
    {
        private readonly string _displayText;
        private readonly InlineHintKind _kind;

        public InlineHintTextElement(string label, InlineHintKind kind)
            : base((" " + label + " ").Length, 0)
        {
            _displayText = " " + label + " ";
            _kind = kind;
        }

        public override Avalonia.Media.TextFormatting.TextRun CreateTextRun(
            int endOffset,
            ITextRunConstructionContext context)
        {
            var properties = TextRunProperties.Clone();
            properties.SetFontRenderingEmSize(11);
            var (fgKey, fgFallback, bgKey, bgFallback) = _kind switch
            {
                InlineHintKind.DebugChangedValue => ("Debug.ChangedValueFg", "#F0B45A", "Debug.ChangedValueBg", "#383020"),
                InlineHintKind.DebugValue => ("Debug.InlineValueFg", "#8F98A8", "Debug.InlineValueBg", "#2A2E37"),
                InlineHintKind.ProfilerHeat => ("Profiler.HeatWarm", "#C98A2C", "Surface.Card", "#26282E"),
                _ => ("Editor.InlayHintFg", "#7A7E87", "Editor.InlayHintBg", "#27292E")
            };
            properties.SetForegroundBrush(ThemeResourceResolver.ResolveBrush(fgKey, fgFallback, context.TextView));
            properties.SetBackgroundBrush(ThemeResourceResolver.ResolveBrush(bgKey, bgFallback, context.TextView));
            return new Avalonia.Media.TextFormatting.TextCharacters(_displayText, properties);
        }
    }
}

/// <summary>按语义令牌调色板为可见文本着色；开关关闭或能力缺失时不接入，回落到 TextMate 语法着色。</summary>
public sealed class SemanticTokenColorizer : DocumentColorizingTransformer
{
    public IReadOnlyList<LspSemanticToken> Tokens { get; set; } = [];
    public bool Enabled { get; set; }
    public bool HighContrast { get; set; }
    public Dictionary<string, IBrush> Brushes { get; set; } = new Dictionary<string, IBrush>(StringComparer.OrdinalIgnoreCase);

    protected override void ColorizeLine(DocumentLine line)
    {
        if (!Enabled || Tokens.Count == 0) return;
        var lineIndex = line.LineNumber - 1;
        foreach (var token in Tokens)
        {
            if (token.Line != lineIndex) continue;
            var start = Math.Clamp(line.Offset + token.Character, line.Offset, line.EndOffset);
            var end = Math.Clamp(start + token.Length, start, line.EndOffset);
            if (end <= start) continue;
            var color = SemanticTokenPalette.ResolveColor(token, Enabled, HighContrast);
            if (color is null) continue;
            if (!Brushes.TryGetValue(color, out var brush))
            {
                brush = new SolidColorBrush(Color.Parse(color));
                Brushes[color] = brush;
            }

            var resolved = brush;
            ChangeLinePart(start, end, element => element.TextRunProperties.SetForegroundBrush(resolved));
        }
    }
}
