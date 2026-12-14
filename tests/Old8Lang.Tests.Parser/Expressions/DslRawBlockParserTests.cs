using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Expression;

/// <summary>
/// 原文 DSL 块 <c>dsl &lt;id&gt; """…"""</c> 的解析与正文保真测试。
/// </summary>
[Collection("Sequential")]
public class DslRawBlockParserTests
{
    private static DslExpression ParseDslAssignment(string code, int statementIndex = 0)
    {
        var program = ParserTestHost.Parse(code);
        var setStatement = Assert.IsType<SetStatement>(program[statementIndex]);
        return Assert.IsType<DslExpression>(setStatement.Value);
    }

    [Fact]
    public void ParseDslExpression_CapturesIdentifierAndBody()
    {
        var code = "piece <- dsl se \"\"\"\n<p>hello</p>\n\"\"\"\n";

        var expression = ParseDslAssignment(code);

        Assert.Equal("se", expression.DslId);
        Assert.Equal("<p>hello</p>\n", expression.Body);
    }

    [Fact]
    public void ParseDslExpression_BodyPreservesRawText()
    {
        var code = "piece <- dsl se \"\"\"\n" +
                   "# 不是预处理指令\n" +
                   "// 不是注释\n" +
                   "/* 不是块注释 */\n" +
                   "\"双引号\" '单引号' \\ 反斜杠\n" +
                   "\"\"\"\n";
        var expectedBody = "# 不是预处理指令\n" +
                           "// 不是注释\n" +
                           "/* 不是块注释 */\n" +
                           "\"双引号\" '单引号' \\ 反斜杠\n";

        var expression = ParseDslAssignment(code);

        Assert.Equal(expectedBody, expression.Body);
    }

    [Fact]
    public void ParseDslExpression_PreservesCarriageReturns()
    {
        var code = "piece <- dsl se \"\"\"\r\nline1\r\nline2\r\n\"\"\"\r\n";

        var expression = ParseDslAssignment(code);

        Assert.Equal("line1\r\nline2\r\n", expression.Body);
    }

    [Fact]
    public void ParseDslExpression_BodyPositionUsesAbsoluteLine()
    {
        var code = "a <- 1\nb <- 2\npiece <- dsl se \"\"\"\nbody\n\"\"\"\n";

        var expression = ParseDslAssignment(code, statementIndex: 2);

        // 正文起始在前缀行（第 3 行）的下一行，第 4 行、第 1 列（0 基）。
        Assert.Equal(4, expression.BodyPosition.Line);
        Assert.Equal(0, expression.BodyPosition.Column);
        Assert.Equal(expression.DslId, expression.BodyPosition.TokenValue);
    }

    [Fact]
    public void ParseDslExpression_EmptyBody()
    {
        var code = "piece <- dsl se \"\"\"\n\"\"\"\n";

        var expression = ParseDslAssignment(code);

        Assert.Equal("", expression.Body);
        Assert.Equal(2, expression.BodyPosition.Line);
    }

    [Fact]
    public void ParseDslExpression_ClosingQuoteMismatch_ReportsUnterminated()
    {
        // 开启行 3 个引号，正文中单独一行 4 个引号不构成关闭行。
        var code = "piece <- dsl se \"\"\"\nbody\n\"\"\"\"\n";

        var exception = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));

        Assert.Contains("未闭合", exception.Message);
    }

    [Fact]
    public void ParseDslExpression_FewerThanThreeQuotes_NotTreatedAsRawBlock()
    {
        var code = "piece <- dsl se \"\"\n";

        var exception = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));

        Assert.DoesNotContain("原文块", exception.Message);
    }

    [Fact]
    public void ParseDslExpression_OpeningLineTrailingContent_ReportsLayoutError()
    {
        var code = "piece <- dsl se \"\"\" trailing\nbody\n\"\"\"\n";

        var exception = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));

        Assert.Contains("开启行在结束引号后只能包含水平空白", exception.Message);
    }

    [Fact]
    public void ParseDslExpression_HashLinesInsideBody_AreNotDirectives()
    {
        var code = "piece <- dsl se \"\"\"\n#if false\n#endif\n\"\"\"\n";

        var expression = ParseDslAssignment(code);

        Assert.Equal("#if false\n#endif\n", expression.Body);
    }

    [Fact]
    public void Tokenize_InactiveBranch_DoesNotEmitRawDslBlock()
    {
        var code = "#if false\npiece <- dsl se \"\"\"\n未闭合内容\n#endif\na <- 1\n";
        var symbols = new PreprocessorSymbols();

        var (tokens, headerDirectives) = LangTokenizer.TokenizeWithDirectives(code, symbols);

        Assert.DoesNotContain(tokens, token => token.Type == LangTokenType.RawDslBlock);
        var program = new LangParser.LangParser(tokens, headerDirectives, code).ParseProgram();
        Assert.Equal(1, program.Count);
        Assert.IsType<SetStatement>(program[0]);
    }

    [Fact]
    public void Tokenize_RawDslBlock_CarriesAbsoluteBodyLine()
    {
        var code = "// 头注释\na <- 1\npiece <- dsl se \"\"\"\nbody\n\"\"\"\n";

        var tokens = ParserTestHost.Tokenize(code);

        var rawBlock = Assert.Single(tokens, token => token.Type == LangTokenType.RawDslBlock);
        Assert.Equal(4, rawBlock.Line);
        Assert.Equal("body\n", rawBlock.Value);
    }

    [Fact]
    public void ParseDslExpression_PlainDslIdentifierStillWorks()
    {
        var code = "dsl <- 1";

        var program = ParserTestHost.Parse(code);

        var setStatement = Assert.IsType<SetStatement>(program[0]);
        Assert.IsType<ScalarLiteralExpression>(setStatement.Value);
    }
}
