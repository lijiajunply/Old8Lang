using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

public enum CompletionPositionKind
{
    Unspecified,
    StatementStart,
    Expression,
    ClassBody
}

/// <summary>
/// 轻量补全位置分类：基于当前 token 的未闭合块类型与当前行内容，区分
/// 语句起始、表达式与类体，用于限制类体上下文并调整语句关键字优先级。
/// </summary>
public static class CompletionPositionClassifier
{
    private static readonly HashSet<string> ClassLikeHeaders = new(StringComparer.Ordinal)
    {
        "class", "interface", "enum", "record", "struct", "mixin", "extension"
    };

    private static readonly HashSet<string> StatementKeywords = new(StringComparer.Ordinal)
    {
        "if", "elif", "else", "for", "while", "switch", "match", "select",
        "return", "break", "continue", "try", "catch", "finally", "throw",
        "defer", "using", "import", "from", "class", "interface", "enum",
        "record", "struct", "func", "async", "public", "private", "protected",
        "mixin", "extension"
    };

    private static readonly HashSet<string> ClassBodyKeywords = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "static", "readonly", "const", "let",
        "abstract", "override", "func", "async", "class", "interface", "enum",
        "record", "struct", "mixin", "extension", "get", "set", "init"
    };

    private static readonly HashSet<string> DisallowedClassBodyKeywords = new(StringComparer.Ordinal)
    {
        "if", "elif", "else", "for", "while", "switch", "match", "select",
        "case", "default", "try", "catch", "finally", "throw", "return",
        "break", "continue", "defer", "using", "import", "from"
    };

    public static bool IsStatementKeyword(string label) => StatementKeywords.Contains(label);

    public static bool IsAllowedClassBodyKeyword(string label) => ClassBodyKeywords.Contains(label);

    public static bool IsDisallowedInClassBody(string label) =>
        DisallowedClassBodyKeywords.Contains(label);

    public static CompletionPositionKind Classify(DocumentParseResult? document, Position position)
    {
        if (document?.Tokens is not { Count: > 0 } tokens ||
            position.Line < 0 ||
            position.Character < 0)
        {
            return CompletionPositionKind.Unspecified;
        }

        var stack = new Stack<bool>(); // true = class body, false = other block
        var boundaryIndex = 0;
        var lastAllowedIndex = -1;
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (!IsBeforeCursor(token, position))
            {
                break;
            }

            lastAllowedIndex = index;
            switch (token.Type)
            {
                case LangTokenType.LeftBrace:
                    var isClassBody = false;
                    for (var header = boundaryIndex; header < index; header++)
                    {
                        var headerToken = tokens[header];
                        if (headerToken.Type == LangTokenType.Class
                            || headerToken.Type == LangTokenType.Interface
                            || headerToken.Type == LangTokenType.Enum
                            || headerToken.Type == LangTokenType.Record
                            || headerToken.Type == LangTokenType.Struct
                            || headerToken.Type == LangTokenType.Mixin
                            || headerToken.Type == LangTokenType.Extension)
                        {
                            if (ClassLikeHeaders.Contains(headerToken.Value.ToLowerInvariant()) ||
                                headerToken.Type is LangTokenType.Class or LangTokenType.Interface
                                    or LangTokenType.Enum or LangTokenType.Record or LangTokenType.Struct
                                    or LangTokenType.Mixin or LangTokenType.Extension)
                            {
                                isClassBody = true;
                                break;
                            }
                        }
                    }

                    stack.Push(isClassBody);
                    boundaryIndex = index + 1;
                    break;
                case LangTokenType.RightBrace:
                    if (stack.Count > 0)
                    {
                        stack.Pop();
                    }

                    boundaryIndex = index + 1;
                    break;
                case LangTokenType.Semicolon:
                    boundaryIndex = index + 1;
                    break;
            }
        }

        var lineText = GetLinePrefix(document.Text, position);
        var trimmed = lineText.Trim();
        if (trimmed.Length == 0)
        {
            return stack.Count > 0 && stack.Peek()
                ? CompletionPositionKind.ClassBody
                : CompletionPositionKind.StatementStart;
        }

        if (trimmed.StartsWith("return", StringComparison.Ordinal) &&
            (trimmed.Length == 6 || char.IsWhiteSpace(trimmed[6]) || trimmed[6] == '('))
        {
            return CompletionPositionKind.Expression;
        }

        if (lastAllowedIndex >= 0)
        {
            var last = tokens[lastAllowedIndex];
            if (last.Line == position.Line + 1 &&
                last.Type is LangTokenType.Assignment or LangTokenType.Equals or LangTokenType.NotEquals
                    or LangTokenType.Plus or LangTokenType.Minus or LangTokenType.Star or LangTokenType.Slash
                    or LangTokenType.Percent or LangTokenType.And or LangTokenType.Or or LangTokenType.Caret
                    or LangTokenType.Pipe or LangTokenType.Ampersand or LangTokenType.Arrow
                    or LangTokenType.FatArrow or LangTokenType.Comma or LangTokenType.LeftParen
                    or LangTokenType.LeftBracket or LangTokenType.Dot or LangTokenType.QuestionDot
                    or LangTokenType.Question or LangTokenType.Colon or LangTokenType.LessThan
                    or LangTokenType.GreaterThan or LangTokenType.LessThanEquals
                    or LangTokenType.GreaterThanEquals or LangTokenType.Return
                    or LangTokenType.NullishCoalescing)
            {
                return CompletionPositionKind.Expression;
            }
        }

        var assignment = trimmed.IndexOf("<-", StringComparison.Ordinal);
        if (assignment >= 0 || trimmed.Contains("=>", StringComparison.Ordinal))
        {
            return CompletionPositionKind.Expression;
        }

        if (stack.Count > 0 && stack.Peek())
        {
            return CompletionPositionKind.ClassBody;
        }

        return CompletionPositionKind.StatementStart;
    }

    private static string GetLinePrefix(string text, Position position)
    {
        var lineStart = 0;
        for (var line = 0; line < position.Line; line++)
        {
            var newline = text.IndexOf('\n', lineStart);
            if (newline < 0)
            {
                return "";
            }

            lineStart = newline + 1;
        }

        var lineEnd = text.IndexOf('\n', lineStart);
        if (lineEnd < 0)
        {
            lineEnd = text.Length;
        }

        var caret = Math.Min(lineStart + (int)position.Character, lineEnd);
        return text[lineStart..caret].TrimEnd('\r');
    }

    private static bool IsBeforeCursor(LangToken token, Position position)
    {
        var line = token.Line - 1;
        if (line != position.Line)
        {
            return line < position.Line;
        }

        return Math.Max(0, token.Column - 1) < position.Character;
    }
}
