using System.Text;

namespace Old8Lang.Ide.Core.Lsp;

/// <summary>
/// LSP 零起始 UTF-16 坐标与文本编辑应用工具（支持 CRLF/LF、中文、emoji 代理对）。
/// </summary>
public static class TextEditApplier
{
    public static int GetOffsetFromPosition(string text, int line, int utf16Character)
    {
        if (string.IsNullOrEmpty(text) || line <= 0 && utf16Character <= 0)
        {
            return 0;
        }

        int currentLine = 0;
        int index = 0;
        while (index < text.Length && currentLine < line)
        {
            if (text[index] == '\r')
            {
                if (index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index += 2;
                }
                else
                {
                    index++;
                }
                currentLine++;
            }
            else if (text[index] == '\n')
            {
                index++;
                currentLine++;
            }
            else
            {
                index++;
            }
        }

        // C# string 本身以 UTF-16 码元索引，只需防止越过当前行尾
        int lineEnd = index;
        while (lineEnd < text.Length && text[lineEnd] != '\r' && text[lineEnd] != '\n')
        {
            lineEnd++;
        }

        int target = index + Math.Max(0, utf16Character);
        return Math.Clamp(target, index, lineEnd);
    }

    public static (int Line, int Character) GetPositionFromOffset(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        int line = 0;
        int lineStart = 0;
        for (int i = 0; i < offset; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < offset && text[i + 1] == '\n')
                {
                    i++;
                }
                line++;
                lineStart = i + 1;
            }
            else if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return (line, offset - lineStart);
    }

    /// <summary>
    /// 按逆序应用一组非重叠 <see cref="LspTextEdit"/>，保证前序编辑不会漂移后续编辑偏移。
    /// </summary>
    public static string ApplyEdits(string originalText, IReadOnlyList<LspTextEdit> edits)
    {
        if (edits.Count == 0)
        {
            return originalText;
        }

        var resolved = edits
            .Select(e =>
            {
                var start = GetOffsetFromPosition(originalText, e.Range.Start.Line, e.Range.Start.Character);
                var end = GetOffsetFromPosition(originalText, e.Range.End.Line, e.Range.End.Character);
                if (end < start) (start, end) = (end, start);
                return (Start: start, End: end, NewText: e.NewText ?? "");
            })
            .OrderByDescending(e => e.Start)
            .ThenByDescending(e => e.End)
            .ToList();

        var sb = new StringBuilder(originalText);
        foreach (var (start, end, newText) in resolved)
        {
            sb.Remove(start, end - start);
            sb.Insert(start, newText);
        }

        return sb.ToString();
    }
}
