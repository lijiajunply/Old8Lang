using Old8Lang.LanguageServer.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 将内部诊断（1 起始行、UTF-16 0 起始列）映射为 LSP 范围。
/// </summary>
public static class DiagnosticRangeMapper
{
    public static Range GetRange(string[] lines, DiagnosticInfo diagnostic)
    {
        int line = Math.Clamp(diagnostic.Line - 1, 0, Math.Max(0, lines.Length - 1));
        if (lines.Length == 0)
        {
            return new Range(
                new OmniSharp.Extensions.LanguageServer.Protocol.Models.Position(0, 0),
                new OmniSharp.Extensions.LanguageServer.Protocol.Models.Position(0, 0));
        }

        var text = lines[line].AsSpan().TrimEnd('\r');
        int start = Math.Clamp(diagnostic.Column, 0, text.Length);
        int endLine = line;
        int end = start;
        if (diagnostic.EndColumn is { } explicitEnd && (explicitEnd > start || diagnostic.EndLine > diagnostic.Line))
        {
            endLine = Math.Clamp((diagnostic.EndLine ?? diagnostic.Line) - 1, line,
                Math.Max(line, lines.Length - 1));
            var endText = lines[endLine].AsSpan().TrimEnd('\r');
            end = Math.Clamp(explicitEnd, endLine == line ? start : 0, endText.Length);
        }
        else if (start < text.Length)
        {
            if (char.IsLetterOrDigit(text[start]) || text[start] == '_')
            {
                while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
                {
                    end++;
                }
            }
            else
            {
                end += char.IsHighSurrogate(text[start]) && start + 1 < text.Length &&
                       char.IsLowSurrogate(text[start + 1]) ? 2 : 1;
            }
        }

        return new Range(
            new OmniSharp.Extensions.LanguageServer.Protocol.Models.Position(line, start),
            new OmniSharp.Extensions.LanguageServer.Protocol.Models.Position(endLine, end));
    }
}
