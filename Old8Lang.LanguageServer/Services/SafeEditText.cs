using System.Text;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 编辑器安全编辑的公共文本工具：保守识别字符串外的注释，并统一换行/位置计算。
/// </summary>
internal static class SafeEditText
{
    /// <summary>判断一行（或一段文本）在字符串/字符字面量之外是否包含注释标记。</summary>
    public static bool ContainsComment(string text)
    {
        var inDouble = false;
        var inSingle = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inDouble)
            {
                if (ch == '\\')
                {
                    i++;
                    continue;
                }

                if (ch == '"')
                {
                    inDouble = false;
                }

                continue;
            }

            if (inSingle)
            {
                if (ch == '\\')
                {
                    i++;
                    continue;
                }

                if (ch == '\'')
                {
                    inSingle = false;
                }

                continue;
            }

            if (ch == '"')
            {
                inDouble = true;
                continue;
            }

            if (ch == '\'')
            {
                inSingle = true;
                continue;
            }

            if (ch == '/' && i + 1 < text.Length && (text[i + 1] == '/' || text[i + 1] == '*'))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsCommentOnlyLine(string line)
    {
        var trimmed = line.Trim();
        return trimmed.StartsWith("//", StringComparison.Ordinal) ||
               trimmed.StartsWith("/*", StringComparison.Ordinal) ||
               trimmed.StartsWith("*", StringComparison.Ordinal) ||
               trimmed.StartsWith("*/", StringComparison.Ordinal);
    }

    public static string DetectLineEnding(string text)
    {
        var index = text.IndexOf('\n');
        return index > 0 && text[index - 1] == '\r' ? "\r\n" : "\n";
    }

    public static string[] SplitLinesWithoutCr(string text)
    {
        var raw = text.Split('\n');
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i].EndsWith('\r'))
            {
                raw[i] = raw[i][..^1];
            }
        }

        return raw;
    }

    public static (int Line, int Column) PositionToLineColumn(string text, int offset)
    {
        var line = 0;
        var lineStart = 0;
        var clamped = Math.Clamp(offset, 0, text.Length);
        for (var i = 0; i < clamped; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < clamped && text[i + 1] == '\n')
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

        return (line, clamped - lineStart);
    }

    public static string ApplyEdits(string original, IEnumerable<OmniSharp.Extensions.LanguageServer.Protocol.Models.TextEdit> edits)
    {
        var ordered = edits
            .OrderByDescending(edit => edit.Range.Start.Line)
            .ThenByDescending(edit => edit.Range.Start.Character)
            .ToList();
        var builder = new StringBuilder(original);
        foreach (var edit in ordered)
        {
            var start = ToOffset(original, edit.Range.Start.Line, edit.Range.Start.Character);
            var end = ToOffset(original, edit.Range.End.Line, edit.Range.End.Character);
            if (start < 0 || end < start || end > builder.Length)
            {
                continue;
            }

            builder.Remove(start, end - start);
            builder.Insert(start, edit.NewText ?? string.Empty);
        }

        return builder.ToString();
    }

    private static int ToOffset(string text, int line, int character)
    {
        var offset = 0;
        var currentLine = 0;
        while (currentLine < line && offset < text.Length)
        {
            if (text[offset] == '\r')
            {
                offset += offset + 1 < text.Length && text[offset + 1] == '\n' ? 2 : 1;
                currentLine++;
            }
            else if (text[offset] == '\n')
            {
                offset++;
                currentLine++;
            }
            else
            {
                offset++;
            }
        }

        return Math.Min(offset + Math.Max(0, character), text.Length);
    }
}
