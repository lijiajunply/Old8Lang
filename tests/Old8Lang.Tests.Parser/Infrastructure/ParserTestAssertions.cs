using Old8Lang.AST.Statement;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Infrastructure;

/// <summary>解析成功路径的最小结构断言，避免只检查非 null。</summary>
public static class ParserTestAssertions
{
    public static BlockStatement AssertParsed(BlockStatement? program, string code)
    {
        Assert.NotNull(program);
        var hasContent = ParserTestHost.Tokenize(code)
            .Any(token => token.Type != LangTokenType.EndOfFile
                          && token.Type != LangTokenType.Semicolon
                          && !token.Type.ToString().StartsWith("Preprocessor", StringComparison.Ordinal));
        if (hasContent)
        {
            Assert.NotEmpty(program.ImportStatements.Concat(program.OtherStatements));
        }

        return AssertBlock(program);
    }

    public static BlockStatement AssertBlock(BlockStatement? program)
    {
        Assert.NotNull(program);
        var statements = program.ImportStatements.Concat(program.OtherStatements).ToList();
        Assert.All(statements, statement =>
        {
            Assert.True(
                statement.Position.Line > 0,
                $"{statement.GetType().Name} 缺少有效源位置（行号 {statement.Position.Line}）");
            Assert.False(
                string.IsNullOrWhiteSpace(statement.ToString()),
                $"{statement.GetType().Name} 的 AST 文本输出为空");
        });
        return program;
    }
}
