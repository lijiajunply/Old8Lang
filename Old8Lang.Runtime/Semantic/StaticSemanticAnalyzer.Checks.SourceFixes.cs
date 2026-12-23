using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Semantic;

internal sealed partial class StaticSemanticAnalyzer
{
    private IReadOnlyList<StaticTextEdit>? BuildConstructInsertionFix(
        SourcePosition position,
        List<string> labels,
        bool isStatement)
    {
        if (labels.Count == 0 || string.IsNullOrEmpty(_options.SourceText)) return null;
        var source = _options.SourceText.Replace("\r\n", "\n");
        var startOffset = PositionToOffset(source, position);
        if (startOffset < 0 || startOffset >= source.Length) return null;
        if (!FindConstructBraceExtent(source, startOffset, out var openBrace, out var closeBrace)) return null;

        var (closeLineNum, _) = OffsetToPosition(source, closeBrace);
        var existingLines = source.Split('\n');
        var closeIndent = GetLineIndent(existingLines, closeLineNum - 1);
        var caseIndent = FindCaseIndent(existingLines, openBrace, closeBrace) ?? closeIndent + "    ";
        var lines = BuildBranchInsertionLines(labels, isStatement, caseIndent);
        var insertText = string.Join("\n", lines) + "\n";
        return [new StaticTextEdit(_uri, closeLineNum, 0, closeLineNum, 0, insertText)];
    }

    private static bool FindConstructBraceExtent(string source, int startOffset, out int openBrace, out int closeBrace)
    {
        openBrace = -1;
        closeBrace = -1;
        var i = startOffset;
        while (i < source.Length)
        {
            if (source[i] == '/' && i + 1 < source.Length && source[i + 1] == '/')
            {
                i = source.IndexOf('\n', i);
                if (i < 0) return false;
                continue;
            }

            if (source[i] == '/' && i + 1 < source.Length && source[i + 1] == '*')
            {
                var endComment = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (endComment < 0) return false;
                i = endComment + 2;
                continue;
            }

            if (source[i] is '"' or '\'')
            {
                i = SkipQuotedLiteral(source, i);
                continue;
            }

            if (source[i] == '{')
            {
                openBrace = i;
                break;
            }

            i++;
        }

        if (openBrace < 0) return false;
        var depth = 0;
        i = openBrace;
        while (i < source.Length)
        {
            var c = source[i];
            if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
            {
                i = source.IndexOf('\n', i);
                if (i < 0) return false;
                continue;
            }

            if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
            {
                var endComment = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (endComment < 0) return false;
                i = endComment + 2;
                continue;
            }

            if (c is '"' or '\'')
            {
                i = SkipQuotedLiteral(source, i);
                continue;
            }

            if (c == '{') depth++;
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                {
                    closeBrace = i;
                    return true;
                }
            }

            i++;
        }

        return false;
    }

    private static int SkipQuotedLiteral(string source, int start)
    {
        var quote = source[start];
        var i = start + 1;
        while (i < source.Length)
        {
            if (source[i] == '\\')
            {
                i += 2;
                continue;
            }

            if (source[i] == quote) return i + 1;
            i++;
        }

        return source.Length;
    }

    private static string GetLineIndent(string[] lines, int lineIndex)
    {
        if (lineIndex < 0 || lineIndex >= lines.Length) return string.Empty;
        var line = lines[lineIndex];
        var i = 0;
        while (i < line.Length && (line[i] == ' ' || line[i] == '\t')) i++;
        return line[..i];
    }

    private static string? FindCaseIndent(string[] lines, int openBraceOffset, int closeBraceOffset)
    {
        var offset = 0;
        foreach (var line in lines)
        {
            var trimmed = line.TrimStart();
            if (offset + line.Length >= openBraceOffset && offset <= closeBraceOffset &&
                (trimmed.StartsWith("case ", StringComparison.Ordinal) || trimmed.StartsWith("default:", StringComparison.Ordinal)))
            {
                var indentLength = line.Length - trimmed.Length;
                return line[..indentLength];
            }

            offset += line.Length + 1;
        }

        return null;
    }

    private int PositionToOffset(string source, SourcePosition position)
    {
        var normalized = source.Replace("\r\n", "\n");
        var line = Math.Max(1, position.Line);
        var col = Math.Max(0, position.Column);
        var currentLine = 1;
        var offset = 0;
        while (currentLine < line && offset < normalized.Length)
        {
            if (normalized[offset] == '\n') currentLine++;
            offset++;
        }

        return Math.Min(normalized.Length, offset + col);
    }
}
