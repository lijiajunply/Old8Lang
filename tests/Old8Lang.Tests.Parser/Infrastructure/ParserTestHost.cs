using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Infrastructure;

/// <summary>直接串接 Tokenizer 与 LangParser，不经过 LangInterpreter。</summary>
public static class ParserTestHost
{
    public static List<LangToken> Tokenize(string code) => LangTokenizer.Tokenize(code);

    public static BlockStatement Parse(string code, string? fileName = null)
    {
        var (tokens, headerDirectives) = LangTokenizer.TokenizeWithDirectives(code);
        if (tokens is null) throw new SyntaxError(new SourcePosition(1, 1), "语法出错");
        var parser = new LangParser.LangParser(tokens, headerDirectives, code, fileName);
        return parser.ParseProgram();
    }
}
