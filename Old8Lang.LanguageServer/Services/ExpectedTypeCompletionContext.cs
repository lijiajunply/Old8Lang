using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 从明确书写的带类型变量初始化（`name: Type &lt;- `）、当前行 `return` 与简单函数调用实参提取期望类型。
/// 实参优先于外层赋值/返回；只处理能用当前 token 证明的情况，其余上下文返回 null。
/// </summary>
public static class ExpectedTypeCompletionContext
{
    public static string? TryGetExpectedType(
        DocumentParseResult? document,
        Position position,
        WorkspaceIndex? workspaceIndex = null)
    {
        if (document?.Tokens is not { Count: > 0 } tokens ||
            position.Line < 0 ||
            position.Character < 0)
        {
            return null;
        }

        var line = position.Line;
        var character = position.Character;
        var argumentExpectedType = TryGetArgumentExpectedType(
            document,
            tokens,
            line,
            character,
            workspaceIndex);
        if (argumentExpectedType is not null)
        {
            return argumentExpectedType;
        }

        var assignmentIndex = -1;
        var depth = 0;
        for (var i = tokens.Count - 1; i >= 0; i--)
        {
            var token = tokens[i];
            var tokenLine = token.Line - 1;
            if (tokenLine > line)
            {
                continue;
            }

            if (tokenLine < line)
            {
                break;
            }

            if (token.Column >= character)
            {
                continue;
            }

            if (token.Type is LangTokenType.RightParen or LangTokenType.RightBracket
                or LangTokenType.RightBrace)
            {
                depth++;
                continue;
            }

            if (token.Type is LangTokenType.LeftParen or LangTokenType.LeftBracket)
            {
                depth = Math.Max(0, depth - 1);
                continue;
            }

            if (token.Type == LangTokenType.LeftBrace)
            {
                if (depth > 0)
                {
                    depth--;
                    continue;
                }

                break;
            }

            if (token.Type == LangTokenType.Semicolon && depth == 0)
            {
                break;
            }

            if (token.Type == LangTokenType.Assignment && depth == 0)
            {
                assignmentIndex = i;
                break;
            }
        }

        if (assignmentIndex < 0)
        {
            return TryGetReturnExpectedType(tokens, line, character);
        }

        var assignmentLine = tokens[assignmentIndex].Line;
        var statementStart = 0;
        for (var i = assignmentIndex - 1; i >= 0; i--)
        {
            var token = tokens[i];
            if (token.Line < assignmentLine ||
                token.Type is LangTokenType.Semicolon or LangTokenType.LeftBrace
                    or LangTokenType.RightBrace or LangTokenType.Assignment)
            {
                statementStart = i + 1;
                break;
            }
        }

        var colonIndex = -1;
        for (var i = assignmentIndex - 1; i >= statementStart; i--)
        {
            if (tokens[i].Type == LangTokenType.Colon)
            {
                colonIndex = i;
                break;
            }
        }

        if (colonIndex <= statementStart ||
            tokens[colonIndex - 1].Type != LangTokenType.Identifier ||
            assignmentIndex <= colonIndex + 1)
        {
            return null;
        }

        var parts = new List<string>();
        for (var i = colonIndex + 1; i < assignmentIndex; i++)
        {
            if (tokens[i].Line != assignmentLine)
            {
                return null;
            }

            parts.Add(tokens[i].Value);
        }

        var expectedType = string.Concat(parts).Trim();
        return expectedType.Length is > 0 and <= 128 ? expectedType : null;
    }

    private static string? TryGetReturnExpectedType(
        List<LangToken> tokens,
        int line,
        int character)
    {
        var hasReturn = false;
        var depth = 0;
        for (var i = tokens.Count - 1; i >= 0; i--)
        {
            var token = tokens[i];
            var tokenLine = token.Line - 1;
            if (tokenLine < line)
            {
                break;
            }

            if (tokenLine > line || token.Column >= character)
            {
                continue;
            }

            if (token.Type is LangTokenType.RightParen or LangTokenType.RightBracket
                or LangTokenType.RightBrace)
            {
                depth++;
                continue;
            }

            if (token.Type is LangTokenType.LeftParen or LangTokenType.LeftBracket)
            {
                depth = Math.Max(0, depth - 1);
                continue;
            }

            if (token.Type == LangTokenType.LeftBrace)
            {
                if (depth > 0)
                {
                    depth--;
                    continue;
                }

                break;
            }

            if (token.Type == LangTokenType.Semicolon && depth == 0)
            {
                break;
            }

            if (token.Type == LangTokenType.Return)
            {
                hasReturn = true;
                break;
            }
        }

        if (!hasReturn)
        {
            return null;
        }

        var openBraces = new List<int>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (!IsBeforeCursor(token, line, character))
            {
                break;
            }

            if (token.Type == LangTokenType.LeftBrace)
            {
                openBraces.Add(i);
            }
            else if (token.Type == LangTokenType.RightBrace && openBraces.Count > 0)
            {
                openBraces.RemoveAt(openBraces.Count - 1);
            }
        }

        for (var scope = openBraces.Count - 1; scope >= 0; scope--)
        {
            var openIndex = openBraces[scope];
            var headerStart = 0;
            for (var i = openIndex - 1; i >= 0; i--)
            {
                if (tokens[i].Type is LangTokenType.LeftBrace or LangTokenType.RightBrace
                    or LangTokenType.Semicolon)
                {
                    headerStart = i + 1;
                    break;
                }
            }

            var funcIndex = -1;
            for (var i = headerStart; i < openIndex; i++)
            {
                if (tokens[i].Type == LangTokenType.Func)
                {
                    funcIndex = i;
                }
            }

            if (funcIndex < 0)
            {
                continue;
            }

            var parameterStart = -1;
            for (var i = funcIndex + 1; i < openIndex; i++)
            {
                if (tokens[i].Type == LangTokenType.LeftParen)
                {
                    parameterStart = i;
                    break;
                }
            }

            if (parameterStart < 0)
            {
                return null;
            }

            var parameterDepth = 0;
            var parameterEnd = -1;
            for (var i = parameterStart; i < openIndex; i++)
            {
                if (tokens[i].Type == LangTokenType.LeftParen)
                {
                    parameterDepth++;
                }
                else if (tokens[i].Type == LangTokenType.RightParen && --parameterDepth == 0)
                {
                    parameterEnd = i;
                    break;
                }
            }

            if (parameterEnd < 0)
            {
                return null;
            }

            var colonIndex = -1;
            for (var i = parameterEnd + 1; i < openIndex; i++)
            {
                if (tokens[i].Type == LangTokenType.Colon)
                {
                    colonIndex = i;
                    break;
                }
            }

            if (colonIndex < 0 || colonIndex + 1 >= openIndex)
            {
                return null;
            }

            var typeParts = new List<string>();
            for (var i = colonIndex + 1; i < openIndex; i++)
            {
                if (tokens[i].Type == LangTokenType.Where)
                {
                    break;
                }
                typeParts.Add(tokens[i].Value);
            }

            var returnType = string.Concat(typeParts).Trim();
            return returnType.Length is > 0 and <= 128 ? returnType : null;
        }

        return null;
    }

    private static string? TryGetArgumentExpectedType(
        DocumentParseResult document,
        List<LangToken> tokens,
        int line,
        int character,
        WorkspaceIndex? workspaceIndex)
    {
        var openParens = new List<int>();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (!IsBeforeCursor(tokens[i], line, character))
            {
                break;
            }

            if (tokens[i].Type == LangTokenType.LeftParen)
            {
                openParens.Add(i);
            }
            else if (tokens[i].Type == LangTokenType.RightParen && openParens.Count > 0)
            {
                openParens.RemoveAt(openParens.Count - 1);
            }
        }

        if (openParens.Count == 0)
        {
            return null;
        }

        var openIndex = openParens[^1];
        if (openIndex == 0)
        {
            return null;
        }

        var calleeIndex = openIndex - 1;
        if (tokens[calleeIndex].Type != LangTokenType.Identifier ||
            (calleeIndex > 0 && tokens[calleeIndex - 1].Type == LangTokenType.Func))
        {
            return null;
        }

        var argumentIndex = 0;
        var segmentStart = openIndex + 1;
        var argumentDepth = 0;
        for (var i = openIndex + 1; i < tokens.Count; i++)
        {
            if (!IsBeforeCursor(tokens[i], line, character))
            {
                break;
            }

            var token = tokens[i];
            if (token.Type is LangTokenType.LeftParen or LangTokenType.LeftBracket
                or LangTokenType.LeftBrace)
            {
                argumentDepth++;
            }
            else if (token.Type is LangTokenType.RightParen or LangTokenType.RightBracket
                     or LangTokenType.RightBrace)
            {
                argumentDepth = Math.Max(0, argumentDepth - 1);
            }
            else if (token.Type == LangTokenType.Comma && argumentDepth == 0)
            {
                argumentIndex++;
                segmentStart = i + 1;
            }
        }

        string? namedArgument = null;
        if (segmentStart + 1 < tokens.Count &&
            IsBeforeCursor(tokens[segmentStart], line, character) &&
            tokens[segmentStart].Type == LangTokenType.Identifier &&
            tokens[segmentStart + 1].Type == LangTokenType.Colon &&
            IsBeforeCursor(tokens[segmentStart + 1], line, character))
        {
            namedArgument = tokens[segmentStart].Value;
        }

        if (calleeIndex > 0 && tokens[calleeIndex - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot)
        {
            return TryGetMemberArgumentExpectedType(
                document,
                tokens,
                calleeIndex,
                argumentIndex,
                namedArgument,
                line,
                character,
                workspaceIndex);
        }

        if (document.SymbolTable is null ||
            !document.SymbolTable.TryGetValue(tokens[calleeIndex].Value, out var symbol))
        {
            return null;
        }

        if (symbol.Kind == Models.SymbolKind.Class)
        {
            return symbol.Members.TryGetValue("init", out var constructor)
                ? GetParameterExpectedType(constructor, argumentIndex, namedArgument)
                : null;
        }

        return GetParameterExpectedType(symbol, argumentIndex, namedArgument);
    }

    private static string? TryGetMemberArgumentExpectedType(
        DocumentParseResult document,
        List<LangToken> tokens,
        int calleeIndex,
        int argumentIndex,
        string? namedArgument,
        int line,
        int character,
        WorkspaceIndex? workspaceIndex)
    {
        var chain = new MemberChainAnalyzer(document, new Position(line, character), workspaceIndex)
            .AnalyzeChainAtDotIndex(calleeIndex - 1);
        if (chain is null)
        {
            return null;
        }

        var resolved = TypeResolver.FindMember(
            chain.TargetType,
            tokens[calleeIndex].Value,
            document.SymbolTable,
            workspaceIndex,
            document.Uri);
        return resolved is null
            ? null
            : GetParameterExpectedType(resolved.Value.Member, argumentIndex, namedArgument);
    }

    private static string? GetParameterExpectedType(
        SymbolInfo symbol,
        int argumentIndex,
        string? namedArgument)
    {
        var parameter = namedArgument is not null
            ? symbol.Parameters.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, namedArgument, StringComparison.Ordinal))
            : argumentIndex >= 0 && argumentIndex < symbol.Parameters.Count
                ? symbol.Parameters[argumentIndex]
                : null;
        if (parameter is null)
        {
            return null;
        }

        var expectedType = parameter.Type?.Trim();
        return expectedType is { Length: > 0 and <= 128 } ? expectedType : null;
    }

    private static bool IsBeforeCursor(LangToken token, int line, int character)
    {
        var tokenLine = token.Line - 1;
        return tokenLine < line || (tokenLine == line && token.Column < character);
    }
}
