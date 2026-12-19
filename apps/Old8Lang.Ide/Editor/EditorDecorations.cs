using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.Editor;

/// <summary>
/// 在 AvaloniaEdit 上绘制诊断波浪线、调试暂停当前行高亮、断点行标记与文档符号高亮。
/// </summary>
public sealed class EditorOverlayRenderer : IBackgroundRenderer
{
    private static readonly IPen ErrorPen = new Pen(new SolidColorBrush(Color.Parse("#F14C4C")), 1.6);
    private static readonly IPen WarningPen = new Pen(new SolidColorBrush(Color.Parse("#CCA700")), 1.4);
    private static readonly IPen InfoPen = new Pen(new SolidColorBrush(Color.Parse("#3794FF")), 1.2);
    private static readonly IBrush StoppedLineBrush = new SolidColorBrush(Color.Parse("#55CCA700"));
    private static readonly IBrush BreakpointLineBrush = new SolidColorBrush(Color.Parse("#33F14C4C"));
    private static readonly IBrush HighlightBrush = new SolidColorBrush(Color.Parse("#443794FF"));

    public IReadOnlyList<LspDiagnostic> Diagnostics { get; set; } = [];
    public IReadOnlyList<LspDocumentHighlight> Highlights { get; set; } = [];
    public HashSet<int> BreakpointLines { get; set; } = [];
    public int? DebugStoppedLine { get; set; }

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (textView.Document is null || !textView.VisualLinesValid) return;

        var doc = textView.Document;

        // 1. 断点行淡红背景 & 调试暂停当前行高亮
        foreach (var visualLine in textView.VisualLines)
        {
            var lineNum = visualLine.FirstDocumentLine.LineNumber;
            if (DebugStoppedLine == lineNum)
            {
                var y = visualLine.VisualTop - textView.ScrollOffset.Y;
                drawingContext.FillRectangle(StoppedLineBrush, new Rect(0, y, textView.Bounds.Width, visualLine.Height));
            }
            else if (BreakpointLines.Contains(lineNum))
            {
                var y = visualLine.VisualTop - textView.ScrollOffset.Y;
                drawingContext.FillRectangle(BreakpointLineBrush, new Rect(0, y, textView.Bounds.Width, visualLine.Height));
            }
        }

        // 2. 文档高亮
        foreach (var h in Highlights)
        {
            DrawRangeFill(textView, doc, drawingContext, h.Range, HighlightBrush);
        }

        // 3. 诊断下划线
        foreach (var d in Diagnostics.OrderByDescending(d => d.Severity ?? 1))
        {
            var pen = d.Severity switch
            {
                null or 1 => ErrorPen,
                2 => WarningPen,
                _ => InfoPen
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
            // 行尾或空行没有字符矩形，使用插入点的实际可视坐标。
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

    private static TextSegment? TryCreateSegment(TextDocument doc, LspRange range)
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

/// <summary>
/// 在行内渲染 LSP InlayHint（参数名提示）和 D08 调试内联变量值（InlineValue）。
/// </summary>
public sealed class InlineHintElementGenerator : VisualLineElementGenerator
{
    public IReadOnlyList<(int Offset, string Label, bool IsDebugValue)> Hints { get; set; } = [];

    public override int GetFirstInterestedOffset(int startOffset)
    {
        int best = -1;
        foreach (var (offset, _, _) in Hints)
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
        var matches = Hints.Where(h => h.Offset == offset && !string.IsNullOrWhiteSpace(h.Label)).ToList();
        if (matches.Count == 0) return null;
        var debug = matches.FirstOrDefault(h => h.IsDebugValue);
        var label = debug.Label ?? string.Join(" · ", matches.Select(h => h.Label).Distinct(StringComparer.Ordinal));
        var isDebug = debug.Label is not null;

        return new InlineHintTextElement(label, isDebug);
    }

    /// <summary>
    /// 以普通文本运行绘制内联提示，避免 <see cref="InlineObjectElement"/> 把行高撑大导致暂停时命中行错位；
    /// 运行值与静态提示使用不同前景/背景标记。
    /// </summary>
    private sealed class InlineHintTextElement : VisualLineElement
    {
        private readonly string _displayText;
        private readonly bool _isDebug;

        public InlineHintTextElement(string label, bool isDebug)
            : base((" " + label + " ").Length, 0)
        {
            _displayText = " " + label + " ";
            _isDebug = isDebug;
        }

        public override Avalonia.Media.TextFormatting.TextRun CreateTextRun(
            int endOffset,
            ITextRunConstructionContext context)
        {
            var properties = TextRunProperties.Clone();
            properties.SetFontRenderingEmSize(11);
            properties.SetForegroundBrush(new SolidColorBrush(Color.Parse(_isDebug ? "#E5C07B" : "#8A8A8A")));
            properties.SetBackgroundBrush(new SolidColorBrush(Color.Parse(_isDebug ? "#33CCA700" : "#22888888")));
            return new Avalonia.Media.TextFormatting.TextCharacters(_displayText, properties);
        }
    }
}


/// <summary>按语义令牌调色板为可见文本着色；开关关闭或能力缺失时不接入，回落到 TextMate 语法着色。</summary>
public sealed class SemanticTokenColorizer : AvaloniaEdit.Rendering.DocumentColorizingTransformer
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
