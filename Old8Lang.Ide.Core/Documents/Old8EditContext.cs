namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// Old8 源码的轻量词法上下文判断：注释/字符串抑制补全、取当前标识符前缀、判断成员访问位置。
/// 只做单趟字符扫描，不解析 AST，供编辑器交互路径使用。
/// </summary>
public static class Old8EditContext
{
    public sealed record IdentifierPrefix(int StartOffset, string Text);

    public static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_';

    public static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>
    /// 返回光标前紧邻的标识符前缀（如 <c>fu</c>），没有时返回空前缀。
    /// </summary>
    public static IdentifierPrefix GetIdentifierPrefix(string text, int caretOffset)
    {
        var offset = Math.Clamp(caretOffset, 0, text.Length);
        var start = offset;
        while (start > 0 && IsIdentifierPart(text[start - 1]))
        {
            start--;
        }

        return new IdentifierPrefix(start, text[start..offset]);
    }

    /// <summary>
    /// 光标前一个非空白字符是否为成员访问点号。
    /// </summary>
    public static bool IsAfterMemberAccessDot(string text, int caretOffset)
    {
        var offset = Math.Clamp(caretOffset, 0, text.Length) - 1;
        while (offset >= 0 && char.IsWhiteSpace(text[offset]))
        {
            offset--;
        }

        return offset >= 0 && text[offset] == '.';
    }

    /// <summary>
    /// 判断光标是否位于行注释、块注释或字符串（含文档注释、原始字符串）内部。
    /// 完整原文 DSL 块的正文交给插件处理，不算宿主字符串。数字小数点不算成员访问。
    /// </summary>
    public static bool IsInCommentOrString(string text, int caretOffset) =>
        Classify(text, caretOffset) == LexicalRegion.CommentOrString;

    /// <summary>判断光标是否位于完整原文 DSL 块的正文中，补全只使用插件候选。</summary>
    public static bool IsInDslBody(string text, int caretOffset) =>
        Classify(text, caretOffset) == LexicalRegion.DslBody;

    private enum LexicalRegion
    {
        Code,
        CommentOrString,
        DslBody
    }

    private static LexicalRegion Classify(string text, int caretOffset)
    {
        var limit = Math.Clamp(caretOffset, 0, text.Length);
        var inLineComment = false;
        var inBlockComment = false;
        char? quote = null;
        var escaped = false;

        for (var i = 0; i < limit; i++)
        {
            var c = text[i];

            if (inLineComment)
            {
                if (c == '\n')
                {
                    inLineComment = false;
                }

                continue;
            }

            if (inBlockComment)
            {
                if (c == '*' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    inBlockComment = false;
                    i++;
                }

                continue;
            }

            if (quote is not null)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = true;
                }
                else if (c == quote)
                {
                    quote = null;
                }

                continue;
            }

            if (c == '/' && i + 1 < text.Length)
            {
                if (text[i + 1] == '/')
                {
                    inLineComment = true;
                    i++;
                    continue;
                }

                if (text[i + 1] == '*')
                {
                    inBlockComment = true;
                    i++;
                    continue;
                }
            }

            if (c == '"' && i + 2 < text.Length && text[i + 1] == '"' && text[i + 2] == '"')
            {
                if (IsDslOpening(text, i))
                {
                    var quoteCount = 0;
                    while (i + quoteCount < text.Length && text[i + quoteCount] == '"')
                    {
                        quoteCount++;
                    }

                    var newline = text.IndexOf('\n', i + quoteCount);
                    if (newline < 0)
                    {
                        return LexicalRegion.CommentOrString;
                    }

                    var bodyStart = newline + 1;
                    if (!TryFindDslClosingLine(text, bodyStart, quoteCount, out var closingLineStart, out var blockEnd))
                    {
                        return LexicalRegion.CommentOrString;
                    }

                    if (limit >= bodyStart && limit < closingLineStart)
                    {
                        return LexicalRegion.DslBody;
                    }

                    if (limit < blockEnd)
                    {
                        return LexicalRegion.CommentOrString;
                    }

                    i = blockEnd - 1;
                    continue;
                }

                var closingIndex = text.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
                var rawEnd = closingIndex < 0 ? text.Length : closingIndex + 3;
                if (limit < rawEnd)
                {
                    return LexicalRegion.CommentOrString;
                }

                i = rawEnd - 1;
                continue;
            }

            if (c is '"' or '\'')
            {
                quote = c;
            }
        }

        return inLineComment || inBlockComment || quote is not null
            ? LexicalRegion.CommentOrString
            : LexicalRegion.Code;
    }

    private static bool IsDslOpening(string text, int quoteStart)
    {
        var i = quoteStart;
        while (i > 0 && IsHorizontalSpace(text[i - 1]))
        {
            i--;
        }

        var idEnd = i;
        while (i > 0 && IsIdentifierPart(text[i - 1]))
        {
            i--;
        }

        var idStart = i;
        if (idStart == idEnd || !IsIdentifierStart(text[idStart]))
        {
            return false;
        }

        var spaceEnd = idStart;
        while (i > 0 && IsHorizontalSpace(text[i - 1]))
        {
            i--;
        }

        if (i == spaceEnd)
        {
            return false;
        }

        var dslEnd = i;
        if (dslEnd < 3 || string.CompareOrdinal(text, dslEnd - 3, "dsl", 0, 3) != 0)
        {
            return false;
        }

        var dslStart = dslEnd - 3;
        return dslStart == 0 || !IsIdentifierPart(text[dslStart - 1]);
    }

    private static bool TryFindDslClosingLine(
        string text, int bodyStart, int quoteCount, out int closingLineStart, out int blockEnd)
    {
        var lineStart = bodyStart;
        while (lineStart <= text.Length)
        {
            var lineEnd = lineStart < text.Length ? text.IndexOf('\n', lineStart) : -1;
            var hasNewline = lineEnd >= 0;
            if (!hasNewline)
            {
                lineEnd = text.Length;
            }

            var contentEnd = lineEnd;
            if (contentEnd > lineStart && text[contentEnd - 1] == '\r')
            {
                contentEnd--;
            }

            var cursor = lineStart;
            while (cursor < contentEnd && IsHorizontalSpace(text[cursor]))
            {
                cursor++;
            }

            var quoteBegin = cursor;
            while (cursor < contentEnd && text[cursor] == '"')
            {
                cursor++;
            }

            if (cursor - quoteBegin == quoteCount)
            {
                var tail = cursor;
                while (tail < contentEnd && IsHorizontalSpace(text[tail]))
                {
                    tail++;
                }

                if (tail == contentEnd)
                {
                    closingLineStart = lineStart;
                    blockEnd = hasNewline ? lineEnd + 1 : text.Length;
                    return true;
                }
            }

            if (!hasNewline)
            {
                break;
            }

            lineStart = lineEnd + 1;
        }

        closingLineStart = -1;
        blockEnd = -1;
        return false;
    }

    private static bool IsHorizontalSpace(char c) => c is ' ' or '\t';

    /// <summary>
    /// 数字上下文中的点号（如 <c>3.</c>）不应触发成员补全；标识符末尾的点号（如 <c>user1.</c>）仍按成员访问处理。
    /// </summary>
    public static bool IsDecimalPoint(string text, int caretOffset)
    {
        var offset = Math.Clamp(caretOffset, 0, text.Length) - 1;
        if (offset <= 0 || text[offset] != '.')
        {
            return false;
        }

        var i = offset - 1;
        if (i < 0 || !char.IsDigit(text[i]))
        {
            return false;
        }

        while (i >= 0 && (char.IsDigit(text[i]) || text[i] == '_'))
        {
            i--;
        }

        // 数字前仍紧邻标识符字符时，这属于 user1. 这类成员访问，而不是小数。
        if (i >= 0 && (char.IsLetter(text[i]) || text[i] == '_'))
        {
            return false;
        }

        return true;
    }
}
