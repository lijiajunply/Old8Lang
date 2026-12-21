using System.Text;
using Old8Lang.LangParser;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.LanguageServer.Services;

/// <summary>Partial implementation split from FormattingService.</summary>
public partial class FormattingService
{

    private static List<LineInfo> SplitLines(string content)
    {
        var lines = new List<LineInfo>();
        var position = 0;
        while (position < content.Length)
        {
            var lineStart = position;
            var cursor = position;
            while (cursor < content.Length && content[cursor] != '\n' && content[cursor] != '\r')
            {
                cursor++;
            }

            var text = content[lineStart..cursor];
            var terminator = "";
            if (cursor < content.Length)
            {
                if (content[cursor] == '\r' && cursor + 1 < content.Length && content[cursor + 1] == '\n')
                {
                    terminator = "\r\n";
                    cursor += 2;
                }
                else
                {
                    terminator = content[cursor].ToString();
                    cursor++;
                }
            }

            var leadingWhitespace = 0;
            while (leadingWhitespace < text.Length &&
                   (text[leadingWhitespace] == ' ' || text[leadingWhitespace] == '\t'))
            {
                leadingWhitespace++;
            }

            lines.Add(new LineInfo
            {
                StartOffset = lineStart,
                Text = text,
                Terminator = terminator,
                LeadingWhitespaceLength = leadingWhitespace,
                IsBlank = string.IsNullOrWhiteSpace(text)
            });
            position = cursor;
        }

        return lines;
    }

    private static int FindLineIndexForOffset(List<LineInfo> lines, int offset)
    {
        var low = 0;
        var high = lines.Count - 1;
        var result = 0;
        while (low <= high)
        {
            var middle = low + ((high - low) >> 1);
            if (lines[middle].StartOffset <= offset)
            {
                result = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return result;
    }

    private static bool IsDirectiveOrHeader(string lineText)
    {
        var trimmed = lineText.TrimStart(' ', '\t');
        if (!trimmed.StartsWith('#'))
        {
            return false;
        }

        return trimmed.StartsWith("#!", StringComparison.Ordinal) ||
               trimmed.StartsWith("#if", StringComparison.Ordinal) ||
               trimmed.StartsWith("#elif", StringComparison.Ordinal) ||
               trimmed.StartsWith("#else", StringComparison.Ordinal) ||
               trimmed.StartsWith("#endif", StringComparison.Ordinal) ||
               trimmed.StartsWith("#define", StringComparison.Ordinal) ||
               trimmed.StartsWith("#undef", StringComparison.Ordinal);
    }

    private static int CountLeadingClosingBraces(string lineText)
    {
        var position = 0;
        while (position < lineText.Length && (lineText[position] == ' ' || lineText[position] == '\t'))
        {
            position++;
        }

        var count = 0;
        while (position < lineText.Length && lineText[position] == '}')
        {
            count++;
            position++;
            while (position < lineText.Length && (lineText[position] == ' ' || lineText[position] == '\t'))
            {
                position++;
            }
        }

        return count;
    }

    private static bool IsIdentifierStart(char character)
        => char.IsLetter(character) || character == '_';

    private static bool IsIdentifierPart(char character)
        => char.IsLetterOrDigit(character) || character == '_';

    private sealed class LineInfo
    {
        public int StartOffset { get; init; }
        public required string Text { get; init; }
        public required string Terminator { get; init; }
        public int LeadingWhitespaceLength { get; init; }
        public bool IsBlank { get; init; }
        public bool StartsProtected { get; set; }
        public bool IsDirectiveOrHeader { get; set; }
        public bool IsRawDslLine { get; set; }
        public bool IsEditable { get; set; }
        public int DepthBefore { get; set; }
        public int EffectiveDepth { get; set; }
        public int LeadingCloseCount { get; set; }
        public int NetBraceDelta { get; set; }
        public bool IsChainContinuation { get; set; }
        public int ChainBaseDepth { get; set; }
    }

    private sealed class FormattingAnalysis(FormattingOptions options, List<LineInfo> lines)
    {
        public FormattingOptions Options { get; } = options;
        public List<LineInfo> Lines { get; } = lines;
        public List<(int Start, int End)> ProtectedSpans { get; } = [];
        public bool Unreliable { get; set; }

        public void AddProtectedSpan(int start, int end)
        {
            if (end > start)
            {
                ProtectedSpans.Add((start, end));
            }
        }
    }
}
