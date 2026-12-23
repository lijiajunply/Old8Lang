using System.Text.RegularExpressions;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 在明确标注类型的返回箭头与 as 转换位置，只保留可作为类型名的候选。
/// 只处理能用当前行尾证明的类型语境，其余位置保持原有完整补全。
/// </summary>
public static partial class TypePositionCompletionFilter
{
    private static readonly HashSet<string> TypeKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "int", "double", "string", "bool", "char", "void", "var", "any",
        "object", "number", "dynamic", "tuple", "task", "union",
        "list", "array", "dict", "error"
    };

    [GeneratedRegex(@"(?:\bas|\bisnot|\bis(?:\s+not)?)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ConversionTailRegex();

    [GeneratedRegex(@"\A\s*(?:(?:public|private|protected|static|readonly|const|let)\s+)*[A-Za-z_]\w*\s*:\s*\z", RegexOptions.IgnoreCase)]
    private static partial Regex DeclarationTailRegex();

    public static bool IsTypePosition(DocumentParseResult? document, Position position)
    {
        var text = document?.Text;
        if (string.IsNullOrEmpty(text) ||
            position.Line < 0 ||
            position.Character < 0)
        {
            return false;
        }

        if (CompletionLexicalContext.IsInCommentOrString(document, position))
        {
            return false;
        }

        var lines = text.Split('\n');
        var lineNumber = position.Line;
        if (lineNumber >= lines.Length)
        {
            return false;
        }

        var line = lines[lineNumber].TrimEnd('\r');
        var character = Math.Min(position.Character, line.Length);
        var prefix = line[..character].TrimEnd();
        if (prefix.EndsWith("->", StringComparison.Ordinal))
        {
            return document?.Tokens is { Count: > 0 }
                ? IsFunctionDeclarationReturnArrow(document, position)
                : Regex.IsMatch(
                    prefix,
                    @"\bfunc\s+[A-Za-z_]\w*(?:\s*<[^>\r\n]*>)?\s*\(",
                    RegexOptions.IgnoreCase);
        }

        if (ConversionTailRegex().IsMatch(prefix))
        {
        return !IsImportAliasPosition(document, position, prefix);
        }

        if (!prefix.EndsWith(':'))
        {
            return false;
        }

        if (DeclarationTailRegex().IsMatch(prefix) &&
            !IsInsideExpressionBrace(document, position))
        {
            return true;
        }

        if (IsFunctionReturnColon(document!, position) || IsFunctionReturnColonText(text, position))
        {
            return true;
        }

        var openParen = prefix.LastIndexOf('(');
        var closeParen = prefix.LastIndexOf(')');
        if (openParen <= closeParen)
        {
            return false;
        }

        var header = prefix[..openParen];
        return Regex.IsMatch(header, @"\bfunc\b", RegexOptions.IgnoreCase);
    }

    private static bool IsFunctionReturnColonText(string text, Position position)
    {
        var lines = text.Split('\n');
        if (position.Line < 0 || position.Line >= lines.Length)
        {
            return false;
        }

        var prefixBuilder = new System.Text.StringBuilder();
        for (var i = 0; i <= position.Line; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (i == position.Line)
            {
                var character = Math.Min(position.Character, line.Length);
                prefixBuilder.Append(line[..character]);
            }
            else
            {
                prefixBuilder.Append(line).Append('\n');
            }
        }

        var prefix = prefixBuilder.ToString();
        var lastFunc = prefix.LastIndexOf("func", StringComparison.Ordinal);
        if (lastFunc < 0)
        {
            return false;
        }

        var lastBrace = Math.Max(prefix.LastIndexOf('{'), prefix.LastIndexOf('}'));
        if (lastBrace > lastFunc)
        {
            return false;
        }

        var openParen = prefix.IndexOf('(', lastFunc);
        if (openParen < 0)
        {
            return false;
        }

        var depth = 0;
        var closeParen = -1;
        for (var i = openParen; i < prefix.Length; i++)
        {
            if (prefix[i] == '(') depth++;
            else if (prefix[i] == ')' && --depth == 0)
            {
                closeParen = i;
                break;
            }
        }

        if (closeParen < 0)
        {
            return false;
        }

        var colon = prefix.IndexOf(':', closeParen + 1);
        if (colon < 0)
        {
            return false;
        }

        for (var i = colon + 1; i < prefix.Length; i++)
        {
            var c = prefix[i];
            if (!(char.IsLetterOrDigit(c) || c is '_' or '<' or '>' or ',' or ' ' or '?' or '|' or '&' or '[' or ']'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsFunctionReturnColon(DocumentParseResult document, Position position)
    {
        if (document.Tokens is not { Count: > 0 } tokens)
        {
            return false;
        }

        var sawFunc = false;
        var parenDepth = 0;
        var sawParameterList = false;
        var lastColon = false;
        foreach (var token in tokens)
        {
            if (!IsBeforeCursor(token, position))
            {
                break;
            }

            if (token.Type == LangTokenType.Func)
            {
                sawFunc = true;
                parenDepth = 0;
                sawParameterList = false;
                lastColon = false;
                continue;
            }

            if (!sawFunc)
            {
                continue;
            }

            if (token.Type is LangTokenType.LeftBrace or LangTokenType.Semicolon)
            {
                sawFunc = false;
                lastColon = false;
                continue;
            }

            if (token.Type == LangTokenType.LeftParen)
            {
                parenDepth++;
                lastColon = false;
                continue;
            }

            if (token.Type == LangTokenType.RightParen && parenDepth > 0)
            {
                parenDepth--;
                if (parenDepth == 0)
                {
                    sawParameterList = true;
                }
                lastColon = false;
                continue;
            }

            if (parenDepth == 0 && sawParameterList && token.Type == LangTokenType.Colon)
            {
                lastColon = true;
                continue;
            }

            if (token.Type is LangTokenType.Identifier or LangTokenType.LessThan or LangTokenType.GreaterThan
                or LangTokenType.Comma or LangTokenType.Question or LangTokenType.Pipe or LangTokenType.Ampersand
                or LangTokenType.LeftBracket or LangTokenType.RightBracket or LangTokenType.Null)
            {
                // part of a return type annotation following the colon
                continue;
            }

            lastColon = false;
        }

        return lastColon;
    }

    private static bool IsFunctionDeclarationReturnArrow(
        DocumentParseResult document,
        Position position)
    {
        if (document.Tokens is not { Count: > 0 } tokens)
        {
            return false;
        }

        var arrowIndex = -1;
        for (var index = 0; index < tokens.Count; index++)
        {
            if (!IsBeforeCursor(tokens[index], position))
            {
                break;
            }

            if (tokens[index].Type == LangTokenType.Arrow)
            {
                arrowIndex = index;
            }
        }

        if (arrowIndex <= 0)
        {
            return false;
        }

        var parenDepth = 0;
        var openIndex = -1;
        for (var index = arrowIndex - 1; index >= 0; index--)
        {
            var type = tokens[index].Type;
            if (type == LangTokenType.RightParen)
            {
                parenDepth++;
            }
            else if (type == LangTokenType.LeftParen)
            {
                parenDepth--;
                if (parenDepth == 0)
                {
                    openIndex = index;
                    break;
                }
            }
            else if (type is LangTokenType.Semicolon or LangTokenType.LeftBrace
                     or LangTokenType.RightBrace or LangTokenType.Arrow)
            {
                break;
            }
        }

        if (openIndex <= 0)
        {
            return false;
        }

        var nameIndex = openIndex - 1;
        if (tokens[nameIndex].Type == LangTokenType.GreaterThan)
        {
            var angleDepth = 0;
            for (var index = nameIndex; index >= 0; index--)
            {
                if (tokens[index].Type == LangTokenType.GreaterThan)
                {
                    angleDepth++;
                }
                else if (tokens[index].Type == LangTokenType.LessThan)
                {
                    angleDepth--;
                    if (angleDepth == 0)
                    {
                        nameIndex = index - 1;
                        break;
                    }
                }
            }
        }

        return nameIndex > 0 &&
               tokens[nameIndex].Type == LangTokenType.Identifier &&
               tokens[nameIndex - 1].Type == LangTokenType.Func;
    }

    private static bool IsImportAliasPosition(
        DocumentParseResult? document,
        Position position,
        string prefix)
    {
        if (Regex.IsMatch(prefix, @"\bimport\b", RegexOptions.IgnoreCase))
        {
            return true;
        }

        if (document?.Tokens is not { Count: > 0 } tokens)
        {
            return false;
        }

        var openBraces = new Stack<int>();
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (!IsBeforeCursor(token, position))
            {
                continue;
            }

            if (token.Type == LangTokenType.LeftBrace)
            {
                openBraces.Push(index);
            }
            else if (token.Type == LangTokenType.RightBrace && openBraces.Count > 0)
            {
                openBraces.Pop();
            }
        }

        if (openBraces.Count == 0)
        {
            return false;
        }

        var openIndex = openBraces.Peek();
        return openIndex > 0 && tokens[openIndex - 1].Type == LangTokenType.Import;
    }

    private static bool IsInsideExpressionBrace(DocumentParseResult? document, Position position)
    {
        if (document?.Tokens is not { Count: > 0 } tokens)
        {
            return false;
        }

        var openBraces = new Stack<int>();
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (!IsBeforeCursor(token, position))
            {
                continue;
            }

            if (token.Type == LangTokenType.LeftBrace)
            {
                openBraces.Push(index);
            }
            else if (token.Type == LangTokenType.RightBrace && openBraces.Count > 0)
            {
                openBraces.Pop();
            }
        }

        if (openBraces.Count == 0)
        {
            return false;
        }

        var openIndex = openBraces.Peek();
        if (openIndex == 0)
        {
            return false;
        }

        return tokens[openIndex - 1].Type is LangTokenType.Assignment
            or LangTokenType.LeftParen or LangTokenType.Comma or LangTokenType.LeftBracket
            or LangTokenType.Return or LangTokenType.Colon or LangTokenType.Arrow
            or LangTokenType.FatArrow;
    }

    private static bool IsBeforeCursor(LangToken token, Position position)
    {
        var tokenLine = token.Line - 1;
        if (tokenLine < position.Line)
        {
            return true;
        }

        if (tokenLine > position.Line)
        {
            return false;
        }

        if (token.Column >= position.Character)
        {
            return false;
        }

        var end = token.Column + (token.Value?.Length ?? 0);
        return end < position.Character ||
               token.Type is LangTokenType.LeftBrace or LangTokenType.RightBrace
                   or LangTokenType.Semicolon or LangTokenType.Arrow or LangTokenType.FatArrow;
    }

    public static bool IsTypeCandidate(CompletionItem item)
    {
        if (item.Kind is CompletionItemKind.Class or CompletionItemKind.Interface
            or CompletionItemKind.Enum or CompletionItemKind.TypeParameter
            or CompletionItemKind.Struct)
        {
            return true;
        }

        return item.Kind == CompletionItemKind.Keyword &&
               item.Label is { } label &&
               TypeKeywords.Contains(label);
    }
}
