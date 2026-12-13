using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Diagnostics;

/// <summary>
/// 解析器错误测试 - 覆盖不完整语句、非法表达式、错误信息准确性与后续解析恢复
/// </summary>
[Collection("Sequential")]
public class ParserErrorTests
{
    [Theory]
    [InlineData("a <-")]
    [InlineData("if x > 0 {")]
    [InlineData("func f(a:int { return a }")]
    [InlineData("class Broken {")]
    [InlineData("arr <- [1, 2")]
    [InlineData("dict <- {\"a\": 1")]
    [InlineData("enum { Red, Green }")]
    [InlineData("1 + * 2")]
    public void Parser_IncompleteOrMalformedSyntax_ThrowsSyntaxError(string invalidCode)
    {
        var ex = Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(invalidCode));
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
    }

    [Fact]
    public void Parser_UnclosedStringTemplateBrace_ThrowsSyntaxErrorWithoutHanging()
    {
        var ex = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse("s <- $\"value={x\""));
        Assert.Contains("SYNTAX_ERROR", ex.Message);
    }

    [Theory]
    [InlineData("class A { public static function f() -> void { } }")]
    [InlineData("class A { public function poke() -> void { } }")]
    [InlineData("class A { function f() -> void { } }")]
    public void Parser_ClassMemberWithFunctionKeyword_ThrowsSyntaxError(string code)
    {
        var ex = Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Contains("func", ex.Message);
    }

    [Fact]
    public void Parser_ErrorLocationOnSpecificLine_ReportsAccuratePositionAndMessage()
    {
        var code = @"
a <- 1
b <- 2
c <- (1 + 2
d <- 4
";
        var ex = Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Contains("SYNTAX_ERROR", ex.Message);
        Assert.True(ex.Position.Line >= 4, $"期望错误行号 >= 4，实际为 {ex.Position.Line}");
    }

    [Fact]
    public void Parser_AfterSyntaxError_SubsequentValidCodeParsesAndRunsCleanly()
    {
        Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse("class Unclosed { public x <- 1"));

        var validAst = ParserTestHost.Parse("ok <- 21 * 2");

        Assert.NotNull(validAst);
    }

    [Fact]
    public void Parser_MissingFunctionBodyAndInvalidForHeader_ThrowsSyntaxError()
    {
        Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse("func noBody(x:int) -> int"));
        Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse("for <- 0, i < 10, i++ {}"));
    }
}
