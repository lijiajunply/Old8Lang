using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace Old8Lang.Ide.Editor;

/// <summary>
/// 环境文件的本地词法着色：键、等号、引号、值与注释分色；
/// <c>.old8env</c> 保留值内 <c>#</c>，通用 <c>.env</c> 把空白后的 <c>#</c> 视为行尾注释。
/// </summary>
public sealed class EnvLineColorizer : DocumentColorizingTransformer
{
    private static readonly IBrush KeyBrush = new SolidColorBrush(Color.Parse("#4F9FE0"));
    private static readonly IBrush PunctBrush = new SolidColorBrush(Color.Parse("#9AA4B2"));
    private static readonly IBrush ValueBrush = new SolidColorBrush(Color.Parse("#3FAE7A"));
    private static readonly IBrush QuoteBrush = new SolidColorBrush(Color.Parse("#C586C0"));
    private static readonly IBrush CommentBrush = new SolidColorBrush(Color.Parse("#7F8C99"));
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#D06A6A"));

    /// <summary>当前文档是否为 <c>.old8env</c> 系列（值内 <c>#</c> 不剥离）。</summary>
    public bool IsOld8EnvFormat { get; set; } = true;

    protected override void ColorizeLine(DocumentLine line)
    {
        var document = CurrentContext.Document;
        var raw = document.GetText(line);
        var content = raw.TrimEnd();
        if (content.Length == 0)
        {
            return;
        }

        var trimmed = content.TrimStart();
        if (trimmed.StartsWith('#'))
        {
            ApplyColor(line.Offset, line.Offset + content.Length, CommentBrush);
            return;
        }

        var eq = content.IndexOf('=');
        if (eq < 0)
        {
            ApplyColor(line.Offset, line.Offset + content.Length, ErrorBrush);
            return;
        }

        ApplyColor(line.Offset, line.Offset + eq, KeyBrush);
        ApplyColor(line.Offset + eq, line.Offset + eq + 1, PunctBrush);

        var valueStart = eq + 1;
        while (valueStart < content.Length && char.IsWhiteSpace(content[valueStart]))
        {
            valueStart++;
        }

        var valueEnd = content.Length;
        if (!IsOld8EnvFormat)
        {
            // 通用 .env：引号内的 # 属于值，只有引号外、空白后的 # 才是注释。
            char? quote = null;
            var escaped = false;
            for (var i = valueStart; i < content.Length; i++)
            {
                var c = content[i];
                if (quote is not null)
                {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == quote) quote = null;
                    continue;
                }

                if (c is '"' or '\'')
                {
                    quote = c;
                    continue;
                }

                if (c == '#' && i > valueStart && char.IsWhiteSpace(content[i - 1]))
                {
                    valueEnd = i;
                    break;
                }
            }
        }

        if (valueEnd > valueStart)
        {
            ApplyColor(line.Offset + valueStart, line.Offset + valueEnd, ValueBrush);
            for (var i = valueStart; i < valueEnd; i++)
            {
                if (content[i] is '"' or '\'')
                {
                    ApplyColor(line.Offset + i, line.Offset + i + 1, QuoteBrush);
                }
            }
        }

        if (valueEnd < content.Length)
        {
            ApplyColor(line.Offset + valueEnd, line.Offset + content.Length, CommentBrush);
        }
    }

    private void ApplyColor(int start, int end, IBrush brush)
    {
        if (end <= start)
        {
            return;
        }

        ChangeLinePart(start, end, element => element.TextRunProperties.SetForegroundBrush(brush));
    }
}
