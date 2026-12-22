using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>补全恢复的文本位置、括号配对与保守局部变量收集启发式。</summary>
internal static class CompletionRecoveryHeuristics
{
    internal sealed record FallbackDeclaration(
        string Name,
        LangToken Token,
        SymbolKind Kind,
        int FrameId);

    internal static Position PositionFromOffset(string text, int offset)
    {
        var clamped = Math.Clamp(offset, 0, text.Length);
        var line = 0;
        var lineStart = 0;
        for (var i = 0; i < clamped; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < clamped && text[i + 1] == '\n')
                {
                    i++;
                }

                line++;
                lineStart = i + 1;
            }
            else if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return new Position(line, clamped - lineStart);
    }

    internal static List<int> BuildLineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        return starts;
    }

    internal static int OffsetOfLocation(string text, List<int> lineStarts, SourceLocation location)
    {
        if (location.Line < 0 || location.Line >= lineStarts.Count)
        {
            return -1;
        }

        var lineStart = lineStarts[location.Line];
        var lineEnd = location.Line + 1 < lineStarts.Count
            ? lineStarts[location.Line + 1] - 1
            : text.Length;
        if (lineEnd > lineStart && lineEnd <= text.Length && text[lineEnd - 1] == '\r')
        {
            lineEnd--;
        }

        var columnOffset = Math.Max(0, location.Column - 1);
        return Math.Clamp(lineStart + columnOffset, lineStart, Math.Max(lineStart, lineEnd));
    }

    internal static bool NameStartsAt(string text, int offset, string name)
    {
        if (offset < 0 || offset + name.Length > text.Length)
        {
            return false;
        }

        if (string.CompareOrdinal(text, offset, name, 0, name.Length) != 0)
        {
            return false;
        }

        if (offset > 0 && IsIdentifierPart(text[offset - 1]))
        {
            return false;
        }

        var after = offset + name.Length;
        return after >= text.Length || !IsIdentifierPart(text[after]);
    }

    internal static bool DeclarationLineUnchanged(
        string previousText,
        string currentText,
        List<int> previousLineStarts,
        List<int> currentLineStarts,
        int previousOffset,
        int currentOffset)
    {
        return string.Equals(
            GetLineText(previousText, previousLineStarts, previousOffset),
            GetLineText(currentText, currentLineStarts, currentOffset),
            StringComparison.Ordinal);
    }

    internal static string GetLineText(string text, List<int> lineStarts, int offset)
    {
        var line = 0;
        for (var i = 0; i < lineStarts.Count; i++)
        {
            if (lineStarts[i] <= offset)
            {
                line = i;
            }
            else
            {
                break;
            }
        }

        var start = lineStarts[line];
        var end = line + 1 < lineStarts.Count ? lineStarts[line + 1] - 1 : text.Length;
        if (end > start && end <= text.Length && text[end - 1] == '\r')
        {
            end--;
        }

        return text[start..end];
    }

    internal static int BraceDepthAt(List<LangToken> tokens, List<int> lineStarts, int offset)
    {
        var depth = 0;
        foreach (var token in tokens)
        {
            var tokenLine = token.Line - 1;
            if (tokenLine < 0 || tokenLine >= lineStarts.Count)
            {
                continue;
            }

            var tokenOffset = lineStarts[tokenLine] + Math.Max(0, token.Column - 1);
            if (tokenOffset >= offset)
            {
                break;
            }

            if (token.Type == LangTokenType.LeftBrace)
            {
                depth++;
            }
            else if (token.Type == LangTokenType.RightBrace)
            {
                depth = Math.Max(0, depth - 1);
            }
        }

        return depth;
    }

    /// <summary>
    /// 解析失败且没有可恢复 AST 时，仅从当前 token 收集光标前、当前活动块（及祖先块）
    /// 内的局部变量与当前函数形参；不返回关键词、内置项、未知符号或任何自动导入。
    /// </summary>
    public static IReadOnlyList<SymbolInfo> TryCollectConservativeLocals(
        DocumentParseResult? document,
        Position position,
        CancellationToken cancellationToken)
    {
        if (document?.Tokens is not { Count: > 0 } tokens)
        {
            return [];
        }

        var stack = new Stack<int>();
        stack.Push(0);
        var nextFrameId = 1;
        var declarations = new List<FallbackDeclaration>();
        var pendingScopedDeclarations = new List<FallbackDeclaration>();
        for (var index = 0; index < tokens.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (!IsBeforePosition(token, position))
            {
                break;
            }

            switch (token.Type)
            {
                case LangTokenType.Func:
                    if (TryReadParameters(tokens, index, out var parameters, out var closeIndex))
                    {
                        pendingScopedDeclarations = parameters;
                        index = closeIndex;
                    }

                    break;
                case LangTokenType.For:
                    if (TryReadLoopVariable(tokens, index, out var loopVariable, out var headerEndIndex))
                    {
                        pendingScopedDeclarations = [loopVariable];
                        index = headerEndIndex - 1;
                    }

                    break;
                case LangTokenType.LeftBrace:
                    var frameId = nextFrameId++;
                    stack.Push(frameId);
                    foreach (var parameter in pendingScopedDeclarations)
                    {
                        if (IsBeforePosition(parameter.Token, position))
                        {
                            declarations.Add(parameter with { FrameId = frameId });
                        }
                    }

                    pendingScopedDeclarations.Clear();
                    break;
                case LangTokenType.RightBrace:
                    if (stack.Count <= 1)
                    {
                        return [];
                    }

                    stack.Pop();
                    pendingScopedDeclarations.Clear();
                    break;
                case LangTokenType.Identifier:
                    if (IsCompleteVariableDeclaration(tokens, index) &&
                        (index == 0 || tokens[index - 1].Type is not (LangTokenType.Dot or LangTokenType.Colon)))
                    {
                        declarations.Add(new FallbackDeclaration(
                            token.Value,
                            token,
                            SymbolKind.Variable,
                            stack.Peek()));
                    }

                    break;
            }
        }

        var activeFrames = stack.ToHashSet();
        var result = new List<SymbolInfo>();
        var indexByName = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var declaration in declarations.Where(item => activeFrames.Contains(item.FrameId)))
        {
            var symbol = new SymbolInfo
            {
                Name = declaration.Name,
                Kind = declaration.Kind,
                Location = new SourceLocation
                {
                    Uri = document.Uri,
                    Line = Math.Max(0, declaration.Token.Line - 1),
                    Column = declaration.Token.Column,
                    EndLine = Math.Max(0, declaration.Token.Line - 1),
                    EndColumn = declaration.Token.Column + declaration.Name.Length
                }
            };
            if (indexByName.TryGetValue(declaration.Name, out var existingIndex))
            {
                result[existingIndex] = symbol;
            }
            else
            {
                indexByName[declaration.Name] = result.Count;
                result.Add(symbol);
            }
        }

        return result;
    }

    private static bool IsCompleteVariableDeclaration(List<LangToken> tokens, int index)
    {
        if (index + 1 >= tokens.Count)
        {
            return false;
        }

        if (tokens[index + 1].Type == LangTokenType.Assignment)
        {
            return HasCompleteRightHandSide(tokens, index + 2);
        }

        if (tokens[index + 1].Type != LangTokenType.Colon)
        {
            return false;
        }

        for (var cursor = index + 2;
             cursor < tokens.Count &&
             cursor < index + 32 &&
             tokens[cursor].Line == tokens[index].Line;
             cursor++)
        {
            if (tokens[cursor].Type == LangTokenType.Assignment)
            {
                return HasCompleteRightHandSide(tokens, cursor + 1);
            }

            if (tokens[cursor].Type is LangTokenType.LeftBrace or LangTokenType.RightBrace or
                LangTokenType.Semicolon or LangTokenType.EndOfFile)
            {
                return false;
            }
        }

        return false;
    }

    private static bool HasCompleteRightHandSide(List<LangToken> tokens, int rhsIndex) =>
        rhsIndex < tokens.Count &&
        tokens[rhsIndex].Line == tokens[rhsIndex - 1].Line &&
        tokens[rhsIndex].Type is not (LangTokenType.RightBrace or LangTokenType.Semicolon or
            LangTokenType.EndOfFile);

    private static bool TryReadLoopVariable(
        List<LangToken> tokens,
        int forIndex,
        out FallbackDeclaration variable,
        out int headerEndIndex)
    {
        variable = null!;
        headerEndIndex = forIndex;
        var nameIndex = forIndex + 1;
        if (nameIndex < tokens.Count && tokens[nameIndex].Type == LangTokenType.LeftParen)
        {
            nameIndex++;
        }

        if (nameIndex >= tokens.Count ||
            tokens[nameIndex].Type != LangTokenType.Identifier)
        {
            return false;
        }

        var name = tokens[nameIndex];
        for (var index = nameIndex + 1;
             index < tokens.Count && index <= nameIndex + 24;
             index++)
        {
            var type = tokens[index].Type;
            if (type == LangTokenType.LeftBrace)
            {
                headerEndIndex = index;
                variable = new FallbackDeclaration(
                    name.Value,
                    name,
                    SymbolKind.Variable,
                    FrameId: 0);
                return true;
            }

            if (type is LangTokenType.Assignment or LangTokenType.In)
            {
                continue;
            }

            if (type is LangTokenType.Semicolon or LangTokenType.RightBrace or LangTokenType.EndOfFile)
            {
                return false;
            }
        }

        return false;
    }

    private static bool TryReadParameters(
        List<LangToken> tokens,
        int functionIndex,
        out List<FallbackDeclaration> parameters,
        out int closeIndex)
    {
        parameters = [];
        closeIndex = functionIndex;
        var openIndex = -1;
        for (var index = functionIndex + 1; index < tokens.Count && index <= functionIndex + 16; index++)
        {
            if (tokens[index].Type == LangTokenType.LeftParen)
            {
                openIndex = index;
                break;
            }

            if (tokens[index].Type is LangTokenType.LeftBrace or LangTokenType.Semicolon or
                LangTokenType.Assignment or LangTokenType.EndOfFile)
            {
                return false;
            }
        }

        if (openIndex < 0)
        {
            return false;
        }

        var depth = 0;
        var segment = new List<LangToken>();
        for (var index = openIndex + 1; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token.Type is LangTokenType.LeftParen or LangTokenType.LeftBracket or LangTokenType.LeftBrace)
            {
                depth++;
            }
            else if (token.Type is LangTokenType.RightParen or LangTokenType.RightBracket or LangTokenType.RightBrace)
            {
                if (depth == 0 && token.Type == LangTokenType.RightParen)
                {
                    AddParameter(segment, parameters);
                    closeIndex = index;
                    return true;
                }

                if (depth == 0)
                {
                    return false;
                }

                depth--;
            }

            if (depth == 0 && token.Type == LangTokenType.Comma)
            {
                AddParameter(segment, parameters);
                segment.Clear();
                continue;
            }

            segment.Add(token);
        }

        return false;
    }

    private static void AddParameter(
        List<LangToken> segment,
        List<FallbackDeclaration> parameters)
    {
        var start = 0;
        while (start < segment.Count && segment[start].Type == LangTokenType.Params)
        {
            start++;
        }

        if (start >= segment.Count || segment[start].Type != LangTokenType.Identifier)
        {
            return;
        }

        var nameToken = segment[start];
        if (parameters.Any(item => item.Name == nameToken.Value))
        {
            return;
        }

        parameters.Add(new FallbackDeclaration(
            nameToken.Value,
            nameToken,
            SymbolKind.Parameter,
            FrameId: 0));
    }

    private static bool IsBeforePosition(LangToken token, Position position)
    {
        var line = token.Line - 1;
        if (line != position.Line)
        {
            return line < position.Line;
        }

        return token.Column - 1 < position.Character;
    }

    public static bool HasBalancedBraces(DocumentParseResult? document)
    {
        if (document?.Tokens is not { } tokens)
        {
            return false;
        }

        var depth = 0;
        foreach (var token in tokens)
        {
            if (token.Type == LangTokenType.LeftBrace)
            {
                depth++;
            }
            else if (token.Type == LangTokenType.RightBrace)
            {
                if (depth == 0)
                {
                    return false;
                }

                depth--;
            }
        }

        return depth == 0;
    }

    /// <summary>当前文档存在尚未闭合的花括号块（块深度大于 0）。</summary>
    public static bool HasUnclosedBraces(DocumentParseResult? document)
    {
        if (document?.Tokens is not { } tokens)
        {
            return false;
        }

        var depth = 0;
        foreach (var token in tokens)
        {
            if (token.Type == LangTokenType.LeftBrace)
            {
                depth++;
            }
            else if (token.Type == LangTokenType.RightBrace)
            {
                if (depth == 0) return false;
                depth--;
            }
        }

        return depth > 0;
    }

    private static bool IsIdentifierPart(char value) => char.IsLetterOrDigit(value) || value == '_';

}
