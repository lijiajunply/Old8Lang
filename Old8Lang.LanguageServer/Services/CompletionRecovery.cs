using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>为补全构造不会进入文档缓存或工作区索引的临时作用域。</summary>
internal static class CompletionRecovery
{
    private sealed record FallbackDeclaration(
        string Name,
        LangToken Token,
        Old8Lang.LanguageServer.Models.SymbolKind Kind,
        int FrameId);

    public static DocumentParseResult? TryCloseCurrentLineCalls(
        DocumentParseResult source, Position position, CancellationToken cancellationToken)
    {
        if (source.Tokens is null) return null;
        var lineStart = 0;
        for (var line = 0; line < position.Line; line++)
        {
            var next = source.Text.IndexOf('\n', lineStart);
            if (next < 0) return null;
            lineStart = next + 1;
        }

        var lineEnd = source.Text.IndexOf('\n', lineStart);
        if (lineEnd < 0) lineEnd = source.Text.Length;
        if (lineEnd > lineStart && source.Text[lineEnd - 1] == '\r') lineEnd--;
        var caret = lineStart + position.Character;
        if (caret < lineStart || caret > lineEnd) return null;

        // 只修复本行未闭合的括号；其他错误保守放弃。
        var balance = 0;
        foreach (var token in source.Tokens)
        {
            if (token.Line != position.Line + 1) continue;
            if (token.Type == LangTokenType.LeftParen) balance++;
            else if (token.Type == LangTokenType.RightParen) balance--;
            if (balance < 0) return null;
        }
        if (balance > 16) return null;

        var lineText = source.Text[lineStart..lineEnd];
        var dotRepair = TryRepairIncompleteMemberAccessInLine(source.Text, lineStart, caret, lineEnd);
        var candidates = new List<string>();
        if (dotRepair is not null)
        {
            var withParens = balance > 0
                ? dotRepair + new string(')', balance)
                : dotRepair;
            candidates.Add(source.Text[..lineStart] + withParens + source.Text[lineEnd..]);
        }

        if (balance > 0)
        {
            var withParens = lineText + new string(')', balance);
            var candidate = source.Text[..lineStart] + withParens + source.Text[lineEnd..];
            if (!candidates.Contains(candidate, StringComparer.Ordinal))
            {
                candidates.Add(candidate);
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        foreach (var repairedText in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var repairedTokens = LangTokenizer.Tokenize(repairedText);
                cancellationToken.ThrowIfCancellationRequested();
                var ast = new LangParser.LangParser(repairedTokens, repairedText, source.Uri).ParseProgram();
                var builder = new SymbolTableBuilder(source.Uri, repairedTokens);
                var scope = builder.BuildWithScope(ast);
                cancellationToken.ThrowIfCancellationRequested();
                return new DocumentParseResult
                {
                    Uri = source.Uri,
                    Text = source.Text,
                    Version = source.Version,
                    DocumentVersion = source.DocumentVersion,
                    Tokens = source.Tokens,
                    Ast = ast,
                    RootScope = scope,
                    SymbolTable = scope.Symbols,
                    Diagnostics = source.Diagnostics
                };
            }
            catch (Old8Exception)
            {
                // 尝试下一种保守修复。
            }
        }

        return null;
    }

    /// <summary>
    /// 光标处是未完成的成员访问点号（如 <c>obj.</c>、<c>obj.prefix</c>、<c>obj?.</c>）时，
    /// 把点号替换为临时成员调用，使后续表达式（如 <c>a. + b</c>）仍能通过解析。
    /// </summary>
    private static string? TryRepairIncompleteMemberAccessInLine(
        string text,
        int lineStart,
        int caret,
        int lineEnd)
    {
        var prefixStart = caret;
        while (prefixStart > lineStart && IsIdentifierPart(text[prefixStart - 1]))
        {
            prefixStart--;
        }

        var dot = prefixStart - 1;
        while (dot >= lineStart && text[dot] is ' ' or '\t')
        {
            dot--;
        }

        if (dot < lineStart || text[dot] != '.')
        {
            return null;
        }

        // 数字小数点不是成员访问。
        if (dot > lineStart && char.IsDigit(text[dot - 1]))
        {
            var digitStart = dot - 1;
            while (digitStart > lineStart && (char.IsDigit(text[digitStart - 1]) || text[digitStart - 1] == '_'))
            {
                digitStart--;
            }

            if (digitStart == lineStart || !IsIdentifierPart(text[digitStart - 1]))
            {
                return null;
            }
        }

        var lineText = text[lineStart..lineEnd];
        var relativeDot = dot - lineStart;
        return lineText[..relativeDot] + ".__old8_complete__()" + lineText[(relativeDot + 1)..];
    }

    private static bool IsIdentifierPart(char value) => char.IsLetterOrDigit(value) || value == '_';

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
                            Old8Lang.LanguageServer.Models.SymbolKind.Variable,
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
                    Line = declaration.Token.Line,
                    Column = declaration.Token.Column,
                    EndLine = declaration.Token.Line,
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
                    Old8Lang.LanguageServer.Models.SymbolKind.Variable,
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
            Old8Lang.LanguageServer.Models.SymbolKind.Parameter,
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
}
