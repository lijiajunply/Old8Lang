using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Lexing;

/// <summary>
/// T32：数字分隔符 _ 仅允许位于两个数字之间（整数、小数、指数）。
/// </summary>
[Collection("Sequential")]
public class NumericSeparatorLexingTests
{
    [Theory]
    [InlineData("999_999_999", "999_999_999")]
    [InlineData("1_000.5_0", "1_000.5_0")]
    [InlineData("1_0e1_0", "1_0e1_0")]
    [InlineData("-1_000", "-1_000")]
    public void Tokenize_ValidNumericSeparators_StaysSingleNumberToken(string code, string expected)
    {
        var tokens = ParserTestHost.Tokenize(code);
        var number = Assert.Single(tokens, token => token.Type == LangTokenType.Number);
        Assert.Equal(expected, number.Value);
        Assert.Equal(LangTokenType.Number, tokens[^1].Type);
    }

    [Theory]
    [InlineData("999_999_999", 999999999)]
    [InlineData("1_000.5_0", 1000.5)]
    [InlineData("1_0e1_0", 1e11)]
    [InlineData("-1_000", -1000)]
    public void Parse_ValidNumericSeparators_NormalizesValue(string expression, double expected)
    {
        var program = ParserTestHost.Parse($"x <- {expression}");
        var set = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        var literal = Assert.IsType<ScalarLiteralExpression>(set.Value);
        Assert.Equal(expected, Convert.ToDouble(literal.LiteralValue, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Parse_UnderscoreNumber_IsEquivalentToPlainNumber()
    {
        var plain = ParserTestHost.Parse("x <- 999999999");
        var separated = ParserTestHost.Parse("x <- 999_999_999");
        var plainLiteral = Assert.IsType<ScalarLiteralExpression>(
            Assert.IsType<SetStatement>(plain.OtherStatements[0]).Value);
        var separatedLiteral = Assert.IsType<ScalarLiteralExpression>(
            Assert.IsType<SetStatement>(separated.OtherStatements[0]).Value);
        Assert.Equal(plainLiteral.LiteralValue, separatedLiteral.LiteralValue);
    }

    [Theory]
    [InlineData("x <- 123_")]
    [InlineData("x <- 123__4")]
    [InlineData("x <- 1_.5")]
    [InlineData("x <- 1._5")]
    [InlineData("x <- 1e_5")]
    [InlineData("x <- 1e+_5")]
    [InlineData("x <- 1e5_")]
    [InlineData("x <- 1_0__0")]
    public void Parse_InvalidUnderscorePosition_ThrowsSyntaxErrorAtUnderscore(string code)
    {
        var error = Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Equal(1, error.Position.Line);
        Assert.Equal(code.Contains("__") ? code.IndexOf("__") : code.IndexOf('_'), error.Position.Column);
        Assert.Contains("数字分隔符", error.Message);
    }

    [Fact]
    public void UnderscoreIdentifiers_RemainIdentifiers()
    {
        var program = ParserTestHost.Parse("_x <- 1\nx_1 <- _x");
        Assert.Equal(2, program.OtherStatements.Count);
        Assert.Equal("_x", Assert.IsType<SetStatement>(program.OtherStatements[0]).Id?.IdName);
        Assert.Equal("x_1", Assert.IsType<SetStatement>(program.OtherStatements[1]).Id?.IdName);
    }
}
