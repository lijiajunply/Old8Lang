using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>格式化行级分析辅助：切分行、定位偏移、保护指令/头与标识符判定。</summary>
internal static class FormattingLineHelpers
{
public static List<FormattingLineInfo> SplitLines(string content)
{
    var lines = new List<FormattingLineInfo>();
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

        lines.Add(new FormattingLineInfo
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

public static int FindLineIndexForOffset(List<FormattingLineInfo> lines, int offset)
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

public static bool IsDirectiveOrHeader(string lineText)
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

public static int CountLeadingClosingBraces(string lineText)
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

public static bool IsIdentifierStart(char character)
    => char.IsLetter(character) || character == '_';

public static bool IsIdentifierPart(char character)
    => char.IsLetterOrDigit(character) || character == '_';
}

internal sealed class FormattingLineInfo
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

internal sealed class FormattingAnalysis(FormattingOptions options, List<FormattingLineInfo> lines)
{
    public FormattingOptions Options { get; } = options;
    public List<FormattingLineInfo> Lines { get; } = lines;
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
