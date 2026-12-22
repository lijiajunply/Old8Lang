using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// SymbolTableBuilder 的位置范围与成员文档注释计算辅助类。
/// </summary>
internal static class SymbolTableRangeAndDocHelper
{
    public static SourceLocation CreateBlockRange(string uri, BlockStatement block, SourcePosition fallbackStart)
    {
        var start = block.Position.Line > 0 ? block.Position : fallbackStart;
        var end = block.EndPosition.Line > 0 ? block.EndPosition : ComputeFallbackEndPosition(block, start);

        var startLine = Math.Max(0, start.Line - 1);
        var startCol = Math.Max(0, start.Column);
        var endLine = Math.Max(startLine, end.Line - 1);
        var endCol = end.Line > 0 ? Math.Max(0, end.Column) + 1 : int.MaxValue;

        if (endLine == startLine && endCol < startCol)
        {
            endCol = int.MaxValue;
        }

        return new SourceLocation
        {
            Uri = uri,
            Line = startLine,
            Column = startCol,
            EndLine = endLine,
            EndColumn = endCol
        };
    }

    public static SourceLocation CreateDeclarationBlockRange(string uri, SourcePosition declStart, BlockStatement block)
    {
        var start = declStart.Line > 0 ? declStart : block.Position;
        var end = block.EndPosition.Line > 0 ? block.EndPosition : ComputeFallbackEndPosition(block, start);

        var startLine = Math.Max(0, start.Line - 1);
        var startCol = Math.Max(0, start.Column);
        var endLine = Math.Max(startLine, end.Line - 1);
        var endCol = end.Line > 0 ? Math.Max(0, end.Column) + 1 : int.MaxValue;

        if (endLine == startLine && endCol < startCol)
        {
            endCol = int.MaxValue;
        }

        return new SourceLocation
        {
            Uri = uri,
            Line = startLine,
            Column = startCol,
            EndLine = endLine,
            EndColumn = endCol
        };
    }

    public static SourceLocation CreateLambdaRange(string uri, List<LangToken>? tokens, LambdaExpression lambda)
    {
        if (lambda.Body.EndPosition.Line > 0 || tokens == null || lambda.Position.Line <= 0)
        {
            return CreateDeclarationBlockRange(uri, lambda.Position, lambda.Body);
        }

        var startTokenIndex = -1;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Line == lambda.Position.Line && token.Column == lambda.Position.Column)
            {
                startTokenIndex = i;
                break;
            }
        }

        if (startTokenIndex < 0)
        {
            return CreateDeclarationBlockRange(uri, lambda.Position, lambda.Body);
        }

        var arrowIndex = -1;
        for (var i = startTokenIndex + 1; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Type == LangTokenType.Arrow)
            {
                arrowIndex = i;
                break;
            }

            if (token.Line > lambda.Position.Line + 1)
            {
                break;
            }
        }

        if (arrowIndex < 0)
        {
            return CreateDeclarationBlockRange(uri, lambda.Position, lambda.Body);
        }

        var lastToken = tokens[arrowIndex];
        var depth = 0;
        for (var i = arrowIndex + 1; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (depth == 0 && token.Type is LangTokenType.Comma or LangTokenType.RightParen
                or LangTokenType.RightBracket or LangTokenType.RightBrace or LangTokenType.Semicolon)
            {
                break;
            }

            if (depth == 0 && token.Line > lastToken.Line)
            {
                break;
            }

            lastToken = token;
            switch (token.Type)
            {
                case LangTokenType.LeftParen or LangTokenType.LeftBracket or LangTokenType.LeftBrace:
                    depth++;
                    break;
                case LangTokenType.RightParen or LangTokenType.RightBracket or LangTokenType.RightBrace:
                    depth--;
                    break;
            }
        }

        var end = new SourcePosition(
            lastToken.Line,
            lastToken.Column + Math.Max(0, lastToken.Value.Length),
            tokenValue: lastToken.Value);
        var startLine = Math.Max(0, lambda.Position.Line - 1);
        var startCol = Math.Max(0, lambda.Position.Column);
        var endLine = Math.Max(startLine, end.Line - 1);
        var endCol = Math.Max(0, end.Column) + 1;

        if (endLine == startLine && endCol < startCol)
        {
            endCol = int.MaxValue;
        }

        return new SourceLocation
        {
            Uri = uri,
            Line = startLine,
            Column = startCol,
            EndLine = endLine,
            EndColumn = endCol
        };
    }

    public static SourceLocation CreateLocation(string uri, SourcePosition primary, int length, SourcePosition fallback = default)
    {
        var pos = primary.Line > 0 ? primary : fallback;
        var line = Math.Max(0, pos.Line - 1);
        var column = Math.Max(0, pos.Column);

        return new SourceLocation
        {
            Uri = uri,
            Line = line,
            Column = column,
            EndLine = line,
            EndColumn = column + Math.Max(0, length)
        };
    }

    public static DocCommentInfo? FindDocCommentForMember(
        List<LangToken>? tokens,
        int classStartTokenIndex,
        int classEndTokenIndex,
        string memberName)
    {
        if (tokens == null) return null;

        int startIndex = classStartTokenIndex >= 0 ? classStartTokenIndex : 0;
        int endIndex = classEndTokenIndex >= 0 ? classEndTokenIndex : tokens.Count;

        for (int i = startIndex; i < endIndex; i++)
        {
            var token = tokens[i];
            if (token.Type == LangTokenType.Identifier && token.Value == memberName)
            {
                bool isMemberDefinition = false;
                if (i + 1 < endIndex)
                {
                    var nextToken = tokens[i + 1];
                    if (nextToken.Type is LangTokenType.Colon or LangTokenType.Assignment or LangTokenType.LeftParen)
                    {
                        isMemberDefinition = true;
                    }
                }

                if (!isMemberDefinition) continue;

                var docCommentTokens = new List<LangToken>();
                var searchIndex = i - 1;
                while (searchIndex >= startIndex)
                {
                    var prevToken = tokens[searchIndex];
                    if (prevToken.Type is LangTokenType.Public or LangTokenType.Private or LangTokenType.Protected
                        or LangTokenType.Static or LangTokenType.Func)
                    {
                        searchIndex--;
                        continue;
                    }

                    if (prevToken.Type == LangTokenType.DocComment)
                    {
                        docCommentTokens.Insert(0, prevToken);
                        searchIndex--;
                        continue;
                    }

                    break;
                }

                if (docCommentTokens.Count > 0)
                {
                    var rawComment = string.Join("\n", docCommentTokens.Select(t => t.Value));
                    return DocCommentParser.Parse(rawComment);
                }

                return null;
            }
        }

        return null;
    }

    public static (int Start, int End) FindClassTokenRange(List<LangToken>? tokens, string className)
    {
        if (tokens == null)
        {
            return (-1, -1);
        }

        for (int i = 0; i < tokens.Count - 1; i++)
        {
            if (tokens[i].Type is LangTokenType.Class or LangTokenType.Interface or LangTokenType.Mixin &&
                tokens[i + 1].Type == LangTokenType.Identifier &&
                tokens[i + 1].Value == className)
            {
                int braceCount = 0;
                bool foundLeftBrace = false;
                for (int j = i + 2; j < tokens.Count; j++)
                {
                    if (tokens[j].Type == LangTokenType.LeftBrace)
                    {
                        braceCount++;
                        foundLeftBrace = true;
                    }
                    else if (tokens[j].Type == LangTokenType.RightBrace)
                    {
                        braceCount--;
                        if (foundLeftBrace && braceCount == 0)
                        {
                            return (i, j + 1);
                        }
                    }
                }

                return (i, tokens.Count);
            }
        }

        return (-1, -1);
    }

    private static SourcePosition ComputeFallbackEndPosition(BlockStatement block, SourcePosition fallbackStart)
    {
        var maxPos = fallbackStart;
        foreach (var stmt in block.ImportStatements.Concat(block.OtherStatements))
        {
            if (stmt.Position.Line > maxPos.Line ||
                (stmt.Position.Line == maxPos.Line && stmt.Position.Column > maxPos.Column))
            {
                maxPos = stmt.Position;
            }
        }

        return maxPos;
    }
}
