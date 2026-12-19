using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

public enum CompletionLexicalKind
{
    Code,
    LineComment,
    BlockComment,
    String,
    RawString
}

/// <summary>
/// 补全位置检测的轻量词法上下文：光标位于行/块注释或字符串内部时，不按代码关键字位置分类。
/// 与编辑器交互层使用相同的单趟扫描规则，但语言服务器不引用 IDE 程序集。
/// </summary>
public static class CompletionLexicalContext
{
    public static bool IsInCommentOrString(DocumentParseResult? document, Position position) =>
        GetKind(document, position) is not CompletionLexicalKind.Code;

    public static CompletionLexicalKind GetKind(DocumentParseResult? document, Position position)
    {
        var text = document?.Text;
        if (string.IsNullOrEmpty(text) ||
            position.Line < 0 ||
            position.Character < 0)
        {
            return CompletionLexicalKind.Code;
        }

        var lineStart = 0;
        for (var line = 0; line < position.Line; line++)
        {
            var next = text.IndexOf('\n', lineStart);
            if (next < 0)
            {
                return CompletionLexicalKind.Code;
            }

            lineStart = next + 1;
        }

        var lineEnd = text.IndexOf('\n', lineStart);
        if (lineEnd < 0)
        {
            lineEnd = text.Length;
        }

        var offset = lineStart + Math.Min((int)position.Character, lineEnd - lineStart);
        return GetKind(text, offset);
    }

    private static CompletionLexicalKind GetKind(string text, int caretOffset)
    {
        var limit = Math.Clamp(caretOffset, 0, text.Length);
        var inLineComment = false;
        var inBlockComment = false;
        var inRawString = false;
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

            if (inRawString)
            {
                if (c == '"' && i + 2 < text.Length && text[i + 1] == '"' && text[i + 2] == '"')
                {
                    inRawString = false;
                    i += 2;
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
                inRawString = true;
                i += 2;
                continue;
            }

            if (c is '"' or '\'')
            {
                quote = c;
            }
        }

        if (inLineComment)
        {
            return CompletionLexicalKind.LineComment;
        }

        if (inBlockComment)
        {
            return CompletionLexicalKind.BlockComment;
        }

        if (inRawString)
        {
            return CompletionLexicalKind.RawString;
        }

        return quote is not null ? CompletionLexicalKind.String : CompletionLexicalKind.Code;
    }
}
