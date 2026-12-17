using Old8Lang.AST;
using Old8Lang.AST.Expression;

namespace Old8Lang.LangParser.Parsers;

public partial class PrimaryParser
{
    private bool HasUserDefinedNameOfFunction()
    {
        if (Context.IsNameDeclaredInVisibleScopes("nameof"))
            return true;

        var tokens = Context.Tokens;
        var currentIndex = Context.CurrentIndex;
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            var isExplicitFunc = tokens[i].Type == LangTokenType.Func &&
                                 ContextualKeywordRegistry.HasIdentity(tokens[i + 1], ContextualKeywordType.Nameof);
            var isOmittedFunc = ContextualKeywordRegistry.HasIdentity(tokens[i], ContextualKeywordType.Nameof) &&
                                IsOmittedNameOfFunctionDeclaration(tokens, i);
            if (!isExplicitFunc && !isOmittedFunc)
                continue;

            // 顶层声明对整个文件可见（含前向引用）；类方法或局部函数只在声明所在花括号范围生效。
            var openBrace = FindEnclosingLeftBrace(tokens, i);
            if (openBrace < 0)
                return true;

            var closeBrace = FindMatchingRightBrace(tokens, openBrace);
            if (currentIndex >= openBrace && currentIndex <= closeBrace)
                return true;
        }

        return false;
    }

    private static bool IsOmittedNameOfFunctionDeclaration(List<LangToken> tokens, int nameIndex)
    {
        if (nameIndex >= tokens.Count || nameIndex + 1 >= tokens.Count ||
            tokens[nameIndex + 1].Type != LangTokenType.LeftParen)
            return false;

        if (nameIndex > 0 && !IsDeclarationBoundary(tokens[nameIndex - 1], tokens[nameIndex]))
            return false;

        var depth = 0;
        var i = nameIndex + 1;
        for (; i < tokens.Count; i++)
        {
            if (tokens[i].Type == LangTokenType.LeftParen)
                depth++;
            else if (tokens[i].Type == LangTokenType.RightParen)
            {
                depth--;
                if (depth == 0)
                    break;
            }
        }

        if (i >= tokens.Count || depth != 0 || i + 1 >= tokens.Count)
            return false;

        var next = tokens[i + 1];
        return next.Type is LangTokenType.Arrow or LangTokenType.LeftBrace or LangTokenType.Colon;
    }

    private static bool IsDeclarationBoundary(LangToken previous, LangToken name)
    {
        if (previous.Line < name.Line)
            return true;

        return previous.Type is LangTokenType.LeftBrace or LangTokenType.RightBrace
            or LangTokenType.Semicolon or LangTokenType.Public or LangTokenType.Private
            or LangTokenType.Protected or LangTokenType.Static or LangTokenType.Abstract
            or LangTokenType.Async or LangTokenType.Extern or LangTokenType.At;
    }

    private static int FindEnclosingLeftBrace(List<LangToken> tokens, int declarationIndex)
    {
        var depth = 0;
        for (var i = declarationIndex - 1; i >= 0; i--)
        {
            if (tokens[i].Type == LangTokenType.RightBrace)
            {
                depth++;
            }
            else if (tokens[i].Type == LangTokenType.LeftBrace)
            {
                if (depth == 0)
                    return i;
                depth--;
            }
        }

        return -1;
    }

    private static int FindMatchingRightBrace(List<LangToken> tokens, int openBraceIndex)
    {
        var depth = 0;
        for (var i = openBraceIndex; i < tokens.Count; i++)
        {
            if (tokens[i].Type == LangTokenType.LeftBrace)
            {
                depth++;
            }
            else if (tokens[i].Type == LangTokenType.RightBrace)
            {
                depth--;
                if (depth == 0)
                    return i;
            }
        }

        return tokens.Count - 1;
    }

    private LangExpression ParseNameOfExpression()
    {
        var start = CurrentToken;
        var position = new SourcePosition(start.Line, start.Column, Context.FileName, start.Value);
        Expect(LangTokenType.Identifier);
        Expect(LangTokenType.LeftParen);

        if (CurrentToken.Type != LangTokenType.Identifier)
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), "nameof", "nameof 只接受名字或可证明的点链");

        var segments = new List<LangId>();
        while (true)
        {
            if (CurrentToken.Type != LangTokenType.Identifier)
                throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value, "nameof 只接受名字或可证明的点链");

            var idToken = CurrentToken;
            if (idToken.Value == "_")
                throw CreateSyntaxError(CreateSourcePosition(idToken), "_", "nameof 不能查询弃元 '_'");

            segments.Add(new LangId(idToken.Value, position: new SourcePosition(idToken.Line, idToken.Column, Context.FileName, idToken.Value)));
            Expect(LangTokenType.Identifier);

            if (CurrentToken.Type != LangTokenType.Dot)
                break;

            Expect(LangTokenType.Dot);
            if (CurrentToken.Type != LangTokenType.Identifier)
                throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value, "nameof 的点链后必须是标识符");
        }

        if (CurrentToken.Type != LangTokenType.RightParen)
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                "nameof 只接受名字或可证明的点链，不能包含调用、索引、字面量或运算");

        Expect(LangTokenType.RightParen);
        return new NameOfExpression(segments, position);
    }
}
