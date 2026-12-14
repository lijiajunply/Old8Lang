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
    /// 判断光标是否位于行注释、块注释或字符串（含文档注释）内部。
    /// 数字小数点不算成员访问。
    /// </summary>
    public static bool IsInCommentOrString(string text, int caretOffset)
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

            if (c is '"' or '\'')
            {
                quote = c;
            }
        }

        return inLineComment || inBlockComment || quote is not null;
    }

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
