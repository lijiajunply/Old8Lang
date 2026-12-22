using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>函数签名影响分析的 token 定位与语法上下文判断辅助。</summary>
internal static class ChangeSignatureTokenHelpers
{
    internal static bool PositionInRange(int line, int column, SourceLocation range)
    {
        if (line < range.Line || line > range.EndLine)
        {
            return false;
        }

        if (line == range.Line && column < range.Column)
        {
            return false;
        }

        if (line == range.EndLine && column > range.EndColumn)
        {
            return false;
        }

        return true;
    }

    internal static (string Name, int TokenIndex)? TryFindAssignmentTargetName(List<LangToken> tokens, int assignmentIndex)
    {
        if (assignmentIndex < 1)
        {
            return null;
        }

        var line = tokens[assignmentIndex].Line;
        var cursor = assignmentIndex - 1;
        // 跳过简单类型标注 `name: type <- value`，优先取冒号前的标识符。
        var colonIndex = -1;
        for (var i = cursor; i >= 0 && tokens[i].Line == line; i--)
        {
            if (tokens[i].Type == LangTokenType.Colon && colonIndex < 0)
            {
                colonIndex = i;
                continue;
            }

            if (tokens[i].Type is LangTokenType.Assignment or LangTokenType.Semicolon or
                LangTokenType.LeftBrace or LangTokenType.RightBrace or LangTokenType.Comma)
            {
                break;
            }

            if (tokens[i].Type == LangTokenType.Identifier)
            {
                if (colonIndex < 0 && i != cursor)
                {
                    // `name: type <- value` 中 `type` 紧挨 `<-`，继续向前找到 `name`。
                    continue;
                }

                return (tokens[i].Value, i);
            }
        }

        if (colonIndex > 0 && tokens[colonIndex - 1].Type == LangTokenType.Identifier)
        {
            return (tokens[colonIndex - 1].Value, colonIndex - 1);
        }

        return null;
    }

    internal static bool IsInsideCallArguments(List<LangToken> tokens, int tokenIndex, out int callNameIndex)
    {
        callNameIndex = -1;
        var parenDepth = 0;
        var bracketDepth = 0;
        var braceDepth = 0;

        for (var i = tokenIndex - 1; i >= 0; i--)
        {
            var type = tokens[i].Type;
            switch (type)
            {
                case LangTokenType.RightParen:
                    parenDepth++;
                    break;
                case LangTokenType.LeftParen:
                    if (parenDepth == 0 && bracketDepth == 0 && braceDepth == 0)
                    {
                        if (i > 0 && tokens[i - 1].Type == LangTokenType.Identifier)
                        {
                            callNameIndex = i - 1;
                            return true;
                        }

                        return false;
                    }

                    parenDepth--;
                    break;
                case LangTokenType.RightBracket:
                    bracketDepth++;
                    break;
                case LangTokenType.LeftBracket:
                    bracketDepth--;
                    break;
                case LangTokenType.RightBrace:
                    braceDepth++;
                    break;
                case LangTokenType.LeftBrace:
                    braceDepth--;
                    break;
            }
        }

        return false;
    }

    internal static bool IsNamedArgumentOrDictKey(List<LangToken> tokens, int tokenIndex)
    {
        if (tokenIndex + 1 >= tokens.Count ||
            tokens[tokenIndex].Type != LangTokenType.Identifier ||
            tokens[tokenIndex + 1].Type != LangTokenType.Colon)
        {
            return false;
        }

        if (tokenIndex == 0)
        {
            return false;
        }

        return tokens[tokenIndex - 1].Type is LangTokenType.LeftParen
            or LangTokenType.LeftBrace
            or LangTokenType.Comma;
    }

    internal static bool HasPublicModifier(List<LangToken> tokens, int nameIndex)
    {
        for (var i = nameIndex - 1; i >= 0 && i >= nameIndex - 12; i--)
        {
            var type = tokens[i].Type;
            if (type == LangTokenType.Public)
            {
                return true;
            }

            if (type is LangTokenType.Func or LangTokenType.Async or LangTokenType.Private
                or LangTokenType.Static or LangTokenType.Protected)
            {
                continue;
            }

            break;
        }

        return false;
    }
}
