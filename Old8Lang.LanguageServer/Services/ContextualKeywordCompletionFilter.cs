using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 按光标所在语法语境筛出可补全的上下文关键字。只影响上下文关键字条目，
/// 不参与普通同名变量、成员或保留关键字的过滤。
/// </summary>
public static class ContextualKeywordCompletionFilter
{
    private enum ScopeKind
    {
        Block,
        Function,
        Class,
        PropertyAccessor,
        Extern
    }

    private sealed record Scope(ScopeKind Kind, int OpenIndex);

    public static HashSet<ContextualKeywordType> GetAllowed(
        DocumentParseResult? document, Position position)
    {
        if (document?.Tokens is not { Count: > 0 } tokens)
        {
            return StatementKeywords();
        }

        var line = position.Line;
        var character = position.Character;
        var before = new List<int>();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (IsBeforeCursor(tokens[i], line, character))
                before.Add(i);
        }

        var scopes = new List<Scope>();
        foreach (var index in before)
        {
            var token = tokens[index];
            if (token.Type == LangTokenType.LeftBrace)
                scopes.Add(new Scope(ClassifyBraceScope(tokens, before, index, scopes), index));
            else if (token.Type == LangTokenType.RightBrace && scopes.Count > 0)
                scopes.RemoveAt(scopes.Count - 1);
        }

        if (scopes.Any(scope => scope.Kind == ScopeKind.Extern))
            return CallingConventionKeywords();

        if (scopes.Count > 0)
        {
            var innermost = scopes[^1];
            switch (innermost.Kind)
            {
                case ScopeKind.Class:
                    return IsExpressionContinuation(tokens, before) ? ExpressionKeywords() : [];
                case ScopeKind.PropertyAccessor:
                    return IsAccessorDeclarationPosition(tokens, before, innermost.OpenIndex)
                        ? AccessorKeywords()
                        : ExpressionKeywords();
                case ScopeKind.Function:
                    return IsExpressionContinuation(tokens, before)
                        ? ExpressionKeywords()
                        : FunctionBodyKeywords();
                default:
                    return scopes.Any(scope => scope.Kind == ScopeKind.Function) &&
                           !IsExpressionContinuation(tokens, before)
                        ? FunctionBodyKeywords()
                        : ExpressionKeywords();
            }
        }

        return ClassifyTopLevel(tokens, before);
    }

    private static bool IsBeforeCursor(LangToken token, int line, int character)
    {
        var tokenLine = token.Line - 1;
        if (tokenLine < line)
            return true;
        if (tokenLine != line || token.Column >= character)
            return false;

        var end = token.Column + (token.Value?.Length ?? 0);
        // 光标正在编辑的标识符/字面量视为当前输入，不作为前一个语法 token
        return end < character || token.Type is LangTokenType.LeftBrace or LangTokenType.RightBrace
            or LangTokenType.Semicolon or LangTokenType.Arrow or LangTokenType.FatArrow;
    }

    private static HashSet<ContextualKeywordType> ClassifyTopLevel(
        List<LangToken> tokens, List<int> before)
    {
        var statementStart = FindStatementStart(tokens, before);
        var statement = before.Skip(statementStart).ToList();
        if (statement.Count == 0)
            return StatementKeywords();

        var externIndex = statement.FindIndex(i => tokens[i].Type == LangTokenType.Extern);
        if (externIndex >= 0)
        {
            var stringIndex = statement.FindIndex(externIndex + 1, i => tokens[i].Type == LangTokenType.String);
            if (stringIndex < 0)
                return [];
            var hasFuncAfterString = statement.Skip(stringIndex + 1)
                .Any(i => tokens[i].Type == LangTokenType.Func);
            return hasFuncAfterString ? [] : CallingConventionKeywords();
        }

        if (statement.Any(i => tokens[i].Type is LangTokenType.Class or LangTokenType.Interface
                or LangTokenType.Record or LangTokenType.Enum or LangTokenType.Mixin
                or LangTokenType.Func or LangTokenType.Import))
            return IsExpressionContinuation(tokens, before) ? ExpressionKeywords() : [];

        return ExpressionKeywords();
    }

    private static bool IsExpressionContinuation(List<LangToken> tokens, List<int> before)
    {
        if (before.Count == 0)
            return false;
        return tokens[before[^1]].Type is LangTokenType.Assignment or LangTokenType.FatArrow;
    }

    private static ScopeKind ClassifyBraceScope(
        List<LangToken> tokens, List<int> before, int openIndex, List<Scope> enclosing)
    {
        var previousOpen = enclosing.Count > 0 ? enclosing[^1].OpenIndex : -1;
        var startPos = before.IndexOf(openIndex);
        var header = new List<int>();
        if (startPos > 0)
        {
            for (var p = startPos - 1; p >= 0; p--)
            {
                var tokenIndex = before[p];
                if (tokenIndex <= previousOpen)
                    break;
                var type = tokens[tokenIndex].Type;
                if (type is LangTokenType.Semicolon or LangTokenType.LeftBrace or LangTokenType.RightBrace)
                    break;
                header.Add(tokenIndex);
            }
            header.Reverse();
        }

        var headerTokens = header.Select(i => tokens[i]).ToList();
        var headerTypes = headerTokens.Select(t => t.Type).ToList();

        if (headerTypes.Contains(LangTokenType.Extern) && headerTypes.Contains(LangTokenType.String))
            return ScopeKind.Extern;

        if (headerTypes.Any(t => t is LangTokenType.Class or LangTokenType.Interface
                or LangTokenType.Record or LangTokenType.Enum or LangTokenType.Mixin) ||
            headerTokens.Any(t => ContextualKeywordRegistry.HasIdentity(t, ContextualKeywordType.Union)))
            return ScopeKind.Class;

        if (headerTypes.Contains(LangTokenType.Func))
            return ScopeKind.Function;

        if (HasTopLevelLeftParen(headerTokens))
            return ScopeKind.Block;

        var enclosingKind = enclosing.Count > 0 ? enclosing[^1].Kind : ScopeKind.Block;
        if (enclosingKind == ScopeKind.Class &&
            headerTokens.Count > 0 &&
            (headerTypes.Contains(LangTokenType.Colon) ||
             headerTypes[0] is LangTokenType.Public or LangTokenType.Private
                 or LangTokenType.Protected or LangTokenType.Static or LangTokenType.Required))
            return ScopeKind.PropertyAccessor;

        return ScopeKind.Block;
    }

    private static bool HasTopLevelLeftParen(List<LangToken> header)
    {
        var depth = 0;
        foreach (var token in header)
        {
            if (token.Type == LangTokenType.LeftParen)
                return true;
            if (token.Type == LangTokenType.RightParen)
                depth = Math.Max(0, depth - 1);
        }

        return false;
    }

    private static bool IsAccessorDeclarationPosition(
        List<LangToken> tokens, List<int> before, int openIndex)
    {
        var position = before.LastIndexOf(openIndex);
        if (position < 0 || position == before.Count - 1)
            return true;

        var last = tokens[before[^1]].Type;
        return last is LangTokenType.LeftBrace or LangTokenType.RightBrace or LangTokenType.Semicolon
            or LangTokenType.Public or LangTokenType.Private or LangTokenType.Protected
            or LangTokenType.Static;
    }

    private static int FindStatementStart(List<LangToken> tokens, List<int> before)
    {
        for (var p = before.Count - 1; p >= 0; p--)
        {
            if (tokens[before[p]].Type is LangTokenType.Semicolon or LangTokenType.LeftBrace
                or LangTokenType.RightBrace)
                return p + 1;
        }

        return 0;
    }

    private static HashSet<ContextualKeywordType> AccessorKeywords() =>
        [ContextualKeywordType.Get, ContextualKeywordType.Set, ContextualKeywordType.Init];

    private static HashSet<ContextualKeywordType> CallingConventionKeywords() =>
        [ContextualKeywordType.Cdecl, ContextualKeywordType.StdCall, ContextualKeywordType.WinApi];

    private static HashSet<ContextualKeywordType> ExpressionKeywords() =>
        [ContextualKeywordType.Nameof, ContextualKeywordType.Dsl, ContextualKeywordType.Comptime];

    private static HashSet<ContextualKeywordType> FunctionBodyKeywords() =>
        [ContextualKeywordType.Nameof, ContextualKeywordType.Dsl, ContextualKeywordType.Comptime,
         ContextualKeywordType.Scope];

    private static HashSet<ContextualKeywordType> StatementKeywords() =>
        [ContextualKeywordType.Nameof, ContextualKeywordType.Dsl, ContextualKeywordType.Union,
         ContextualKeywordType.Type, ContextualKeywordType.Distinct];
}
