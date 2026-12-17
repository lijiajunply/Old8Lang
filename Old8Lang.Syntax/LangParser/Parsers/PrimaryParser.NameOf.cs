using Old8Lang.AST;
using Old8Lang.AST.Expression;

namespace Old8Lang.LangParser.Parsers;

public partial class PrimaryParser
{
    private bool HasUserDefinedNameOfFunction()
    {
        var tokens = Context.Tokens;
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i].Type == LangTokenType.Func &&
                tokens[i + 1].Type == LangTokenType.Identifier &&
                tokens[i + 1].Value == "nameof")
                return true;
        }

        return false;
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
