using System.Text;
using Old8Lang.LangParser;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 代码格式化服务：基于词法保护区的行首缩进分析，只生成合法、可重复应用的最小空白编辑。
/// </summary>
public class FormattingService
{
    public List<TextEdit> FormatDocument(string content, FormattingOptions options)
    {
        if (string.IsNullOrEmpty(content))
        {
            return [];
        }

        var analysis = Analyze(content, options);
        if (analysis.Unreliable || analysis.Lines.Count == 0)
        {
            return [];
        }

        var edits = CollectEdits(analysis, 0, analysis.Lines.Count - 1);
        return ValidateAndReturn(content, analysis, edits);
    }

    public List<TextEdit> FormatRange(string content, Range range, FormattingOptions options)
    {
        if (string.IsNullOrEmpty(content))
        {
            return [];
        }

        if (range.Start.Line == range.End.Line && range.Start.Character == range.End.Character)
        {
            return [];
        }

        var analysis = Analyze(content, options);
        if (analysis.Unreliable || analysis.Lines.Count == 0)
        {
            return [];
        }

        if (range.Start.Line >= analysis.Lines.Count)
        {
            return [];
        }

        var startLine = Math.Max(0, (int)range.Start.Line);
        var lastLine = range.End.Character == 0 && range.End.Line > range.Start.Line
            ? (int)range.End.Line - 1
            : (int)range.End.Line;
        lastLine = Math.Min(lastLine, analysis.Lines.Count - 1);
        if (lastLine < startLine)
        {
            return [];
        }

        var edits = CollectEdits(analysis, startLine, lastLine);
        return ValidateAndReturn(content, analysis, edits);
    }

    private static List<TextEdit> CollectEdits(FormattingAnalysis analysis, int startLine, int lastLine)
    {
        var edits = new List<TextEdit>();
        for (var lineIndex = startLine; lineIndex <= lastLine; lineIndex++)
        {
            var line = analysis.Lines[lineIndex];
            if (!line.IsEditable)
            {
                continue;
            }

            var indent = GetIndentation(line.EffectiveDepth, analysis.Options);
            var existing = line.Text[..line.LeadingWhitespaceLength];
            if (string.Equals(existing, indent, StringComparison.Ordinal))
            {
                continue;
            }

            edits.Add(new TextEdit
            {
                Range = new Range(new Position(lineIndex, 0), new Position(lineIndex, line.LeadingWhitespaceLength)),
                NewText = indent
            });
        }

        return edits;
    }

    private static List<TextEdit> ValidateAndReturn(
        string content,
        FormattingAnalysis analysis,
        List<TextEdit> edits)
    {
        if (edits.Count == 0)
        {
            return edits;
        }

        var result = new StringBuilder(content.Length);
        var position = 0;
        foreach (var edit in edits)
        {
            if (edit.Range.Start.Line != edit.Range.End.Line ||
                edit.Range.Start.Line < 0 || edit.Range.Start.Line >= analysis.Lines.Count)
            {
                return [];
            }

            var line = analysis.Lines[(int)edit.Range.Start.Line];
            var startCharacter = (int)edit.Range.Start.Character;
            var endCharacter = (int)edit.Range.End.Character;
            if (startCharacter < 0 || endCharacter < startCharacter || endCharacter > line.Text.Length)
            {
                return [];
            }

            var startOffset = line.StartOffset + startCharacter;
            var endOffset = line.StartOffset + endCharacter;
            if (startOffset < position || endOffset > content.Length)
            {
                return [];
            }

            if (!IsHorizontalWhitespace(content.AsSpan(startOffset, endOffset - startOffset)) ||
                !IsHorizontalWhitespace(edit.NewText))
            {
                return [];
            }

            if (OverlapsProtectedSpan(analysis, startOffset, endOffset))
            {
                return [];
            }

            result.Append(content, position, startOffset - position);
            result.Append(edit.NewText);
            position = endOffset;
        }

        result.Append(content, position, content.Length - position);
        var formatted = result.ToString();
        if (!string.Equals(ExtractNonWhitespace(content), ExtractNonWhitespace(formatted), StringComparison.Ordinal))
        {
            return [];
        }

        return edits;
    }

    private static bool OverlapsProtectedSpan(FormattingAnalysis analysis, int start, int end)
    {
        foreach (var (spanStart, spanEnd) in analysis.ProtectedSpans)
        {
            if (start < spanEnd && end > spanStart)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsHorizontalWhitespace(ReadOnlySpan<char> text)
    {
        foreach (var character in text)
        {
            if (character != ' ' && character != '\t')
            {
                return false;
            }
        }

        return true;
    }

    private static string ExtractNonWhitespace(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (!char.IsWhiteSpace(character))
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    private static string GetIndentation(int level, FormattingOptions options)
    {
        if (level <= 0)
        {
            return "";
        }

        if (options.InsertSpaces)
        {
            var tabSize = Math.Max(1, (int)options.TabSize);
            return new string(' ', level * tabSize);
        }

        return new string('\t', level);
    }

    private static FormattingAnalysis Analyze(string content, FormattingOptions options)
    {
        var lines = SplitLines(content);
        var analysis = new FormattingAnalysis(options, lines);
        if (lines.Count == 0)
        {
            return analysis;
        }

        var inBlockComment = false;
        var inString = false;
        var inChar = false;
        var blockCommentStart = -1;
        var stringStart = -1;
        var charStart = -1;
        var braceDepth = 0;
        var skipUntilOffset = -1;

        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            line.DepthBefore = braceDepth;

            if (line.StartOffset < skipUntilOffset)
            {
                line.StartsProtected = true;
                line.IsRawDslLine = true;
                line.IsEditable = false;
                line.EffectiveDepth = braceDepth;
                line.NetBraceDelta = 0;
                continue;
            }

            line.StartsProtected = inBlockComment || inString || inChar;
            if (!line.StartsProtected && IsDirectiveOrHeader(line.Text))
            {
                line.IsDirectiveOrHeader = true;
                line.IsEditable = false;
                line.EffectiveDepth = braceDepth;
                line.NetBraceDelta = 0;
                analysis.AddProtectedSpan(line.StartOffset + line.LeadingWhitespaceLength, line.StartOffset + line.Text.Length);
                continue;
            }

            var lineEndOffset = line.StartOffset + line.Text.Length;
            var braceDelta = 0;
            var i = line.StartOffset;
            while (i < lineEndOffset)
            {
                var character = content[i];

                if (inBlockComment)
                {
                    if (character == '*' && i + 1 < content.Length && content[i + 1] == '/')
                    {
                        inBlockComment = false;
                        analysis.AddProtectedSpan(blockCommentStart, i + 2);
                        i += 2;
                    }
                    else
                    {
                        i++;
                    }

                    continue;
                }

                if (inString)
                {
                    if (character == '\\')
                    {
                        i += 2;
                        continue;
                    }

                    if (character == '"')
                    {
                        inString = false;
                        analysis.AddProtectedSpan(stringStart, i + 1);
                    }

                    i++;
                    continue;
                }

                if (inChar)
                {
                    if (character == '\\')
                    {
                        i += 2;
                        continue;
                    }

                    if (character == '\'')
                    {
                        inChar = false;
                        analysis.AddProtectedSpan(charStart, i + 1);
                    }

                    i++;
                    continue;
                }

                if (character == '/' && i + 1 < lineEndOffset && content[i + 1] == '/')
                {
                    analysis.AddProtectedSpan(i, lineEndOffset);
                    break;
                }

                if (character == '/' && i + 1 < content.Length && content[i + 1] == '*')
                {
                    inBlockComment = true;
                    blockCommentStart = i;
                    i += 2;
                    continue;
                }

                if (character == '"')
                {
                    inString = true;
                    stringStart = i;
                    i++;
                    continue;
                }

                if (character == '\'')
                {
                    inChar = true;
                    charStart = i;
                    i++;
                    continue;
                }

                if (IsIdentifierStart(character))
                {
                    var identifierStart = i;
                    i++;
                    while (i < lineEndOffset && IsIdentifierPart(content[i]))
                    {
                        i++;
                    }

                    if (content.AsSpan(identifierStart, i - identifierStart).SequenceEqual("dsl"))
                    {
                        var dslScan = RawDslRegionScanner.TryScan(content, identifierStart);
                        if (dslScan.Kind != RawDslScanKind.NoMatch)
                        {
                            var region = dslScan.Region;
                            var regionStart = identifierStart;
                            var regionEnd = region.End > regionStart ? region.End : Math.Min(content.Length, regionStart + 3);
                            var endLine = FindLineIndexForOffset(lines, Math.Max(regionStart, regionEnd - 1));
                            for (var marked = lineIndex; marked <= endLine && marked < lines.Count; marked++)
                            {
                                lines[marked].IsRawDslLine = true;
                                lines[marked].StartsProtected = true;
                                lines[marked].IsEditable = false;
                            }

                            analysis.AddProtectedSpan(regionStart, regionEnd);
                            skipUntilOffset = regionEnd;
                            braceDelta = 0;
                            i = lineEndOffset;
                            break;
                        }
                    }

                    continue;
                }

                if (character == '{')
                {
                    braceDelta++;
                    i++;
                    continue;
                }

                if (character == '}')
                {
                    braceDelta--;
                    i++;
                    continue;
                }

                i++;
            }

            if (inChar && line.Terminator.Length > 0)
            {
                analysis.Unreliable = true;
                return analysis;
            }

            line.NetBraceDelta = braceDelta;
            braceDepth += braceDelta;
            if (braceDepth < 0)
            {
                analysis.Unreliable = true;
                return analysis;
            }

            line.LeadingCloseCount = CountLeadingClosingBraces(line.Text);
            line.EffectiveDepth = Math.Max(0, line.DepthBefore - line.LeadingCloseCount);
            line.IsEditable = !line.StartsProtected &&
                              !line.IsRawDslLine &&
                              !line.IsDirectiveOrHeader &&
                              !line.IsBlank;
        }

        ApplyChainContinuationIndent(lines);

        if (inBlockComment || inString || inChar)
        {
            analysis.Unreliable = true;
        }

        return analysis;
    }

    private static void ApplyChainContinuationIndent(List<LineInfo> lines)
    {
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            if (line.StartsProtected || line.IsRawDslLine || !IsChainContinuationLine(line.Text))
            {
                continue;
            }

            var previousIndex = lineIndex - 1;
            while (previousIndex >= 0 && IsSkippableChainGap(lines[previousIndex]))
            {
                previousIndex--;
            }

            if (previousIndex < 0)
            {
                continue;
            }

            var previous = lines[previousIndex];
            var baseDepth = previous.IsChainContinuation ? previous.ChainBaseDepth : previous.EffectiveDepth;
            line.ChainBaseDepth = baseDepth;
            line.IsChainContinuation = true;
            line.EffectiveDepth = baseDepth + 1;
        }
    }

    private static bool IsSkippableChainGap(LineInfo line)
    {
        if (line.IsBlank)
        {
            return true;
        }

        var trimmed = line.Text.TrimStart(' ', '\t');
        return trimmed.StartsWith("//", StringComparison.Ordinal);
    }

    private static bool IsChainContinuationLine(string lineText)
    {
        var position = 0;
        while (position < lineText.Length && (lineText[position] == ' ' || lineText[position] == '\t'))
        {
            position++;
        }

        if (position >= lineText.Length || lineText[position] != '.')
        {
            if (position + 1 < lineText.Length &&
                lineText[position] == '?' &&
                lineText[position + 1] == '.')
            {
                position += 2;
            }
            else
            {
                return false;
            }
        }
        else
        {
            position++;
        }

        return position < lineText.Length &&
               (char.IsLetter(lineText[position]) || lineText[position] == '_');
    }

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
