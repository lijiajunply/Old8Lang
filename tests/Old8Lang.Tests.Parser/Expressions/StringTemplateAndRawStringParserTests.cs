using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Syntax;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Expression;

[Collection("Sequential")]
public class StringTemplateAndRawStringParserTests
{
    private static LangExpression ParseAssignedExpression(string code)
    {
        var program = ParserTestHost.Parse(code);
        var statement = Assert.IsType<SetStatement>(program[^1]);
        return statement.Value;
    }

    private static TemplateFormatSpec? SpecFor(StringTemplateValue template, LangExpression expression)
    {
        var index = template.ExpressionList.IndexOf(expression);
        Assert.True(index >= 0);
        return template.FormatSpecs[index];
    }

    [Fact]
    public void Template_FormatAndAlignment_SpecsAreParsed()
    {
        var expression = Assert.IsType<StringTemplateValue>(
            ParseAssignedExpression("s <- $\"{price:F2}|{name,-12}|{id,10:D6}\""));

        Assert.True(expression.HasFormatting);
        var expressions = expression.ExpressionList.Where(e => e is not ScalarLiteralExpression).ToList();
        Assert.Equal(3, expressions.Count);
        Assert.Equal("F2", SpecFor(expression, expressions[0])!.Format);
        Assert.Null(SpecFor(expression, expressions[0])!.Alignment);
        Assert.Null(SpecFor(expression, expressions[1])!.Format);
        Assert.Equal(-12, SpecFor(expression, expressions[1])!.Alignment);
        Assert.Equal(10, SpecFor(expression, expressions[2])!.Alignment);
        Assert.Equal("D6", SpecFor(expression, expressions[2])!.Format);
    }

    [Fact]
    public void Template_NestedExpressionAndEscapes_PreserveSpec()
    {
        var expression = Assert.IsType<StringTemplateValue>(
            ParseAssignedExpression("s <- $\"{{x}}|{(ok ? a : b):F1}|{arr[1:3]}|{add(a: 1, b: 2)}\""));

        var ternary = Assert.Single(expression.ExpressionList.OfType<TernaryExpression>());
        Assert.Equal("F1", SpecFor(expression, ternary)!.Format);
        var slice = Assert.IsType<SliceExpression>(Assert.Single(expression.ExpressionList.OfType<SliceExpression>()));
        Assert.Null(SpecFor(expression, slice)?.Format);
        var call = Assert.IsType<CallExpression>(Assert.Single(expression.ExpressionList.OfType<CallExpression>()));
        Assert.Equal(2, call.NamedArguments.Count);
        Assert.Contains(expression.ExpressionList.OfType<ScalarLiteralExpression>(), part => part.Kind == LiteralKind.String);
    }

    [Fact]
    public void Template_LegacyUnformatted_HasNoFormatSpec()
    {
        var expression = Assert.IsType<StringTemplateValue>(
            ParseAssignedExpression("s <- $\"value={x}|{y}\""));

        Assert.False(expression.HasFormatting);
        Assert.All(expression.FormatSpecs, spec => Assert.Null(spec));
    }

    [Theory]
    [InlineData("id <- 42\ns <- $\"{id:Q}\"", 2)]
    [InlineData("id <- 42\ns <- $\"{id:F100}\"", 2)]
    [InlineData("id <- 42\ns <- $\"{id,4097}\"", 2)]
    public void Template_InvalidSpecifierOrBounds_ReportsLine(string code, int expectedLine)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Equal(expectedLine, error.Position.Line);
    }

    [Fact]
    public void RawString_DedentsNormalizesCrlfAndPreservesBackslashes()
    {
        var code = "s <- \"\"\"\r\n    line1\r\n\r\n    c:\\temp\\new\r\n    \"\"\"\r\n";

        var literal = Assert.IsType<ScalarLiteralExpression>(ParseAssignedExpression(code));

        Assert.Equal(LiteralKind.RawString, literal.Kind);
        Assert.Equal("line1\n\nc:\\temp\\new", Assert.IsType<string>(literal.LiteralValue));
    }

    [Fact]
    public void RawString_ClosingLineIndent_ControlsRemovedPrefix()
    {
        var code = "s <- \"\"\"\n      deeper\n    base\n    \"\"\"\n";

        var literal = Assert.IsType<ScalarLiteralExpression>(ParseAssignedExpression(code));

        Assert.Equal("  deeper\nbase", Assert.IsType<string>(literal.LiteralValue));
    }

    [Fact]
    public void RawString_MissingIndent_ReportsLineInsideString()
    {
        var code = "a <- \"\"\"\n    ok\n  bad\n    \"\"\"";

        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));

        Assert.Equal(3, error.Position.Line);
        Assert.Contains("缺少闭合定界符共同的缩进前缀", error.Message);
    }

    [Theory]
    [InlineData("a <- \"\"\" text\n    ok\n    \"\"\"", 1, "起始定界符必须独立一行")]
    [InlineData("a <- \"\"\"\n    ok\n    \"\"\" + \"x\"", 3, "结束定界符必须独立一行")]
    [InlineData("a <- \"\"\"\n    ok", 1, "未闭合")]
    public void RawString_DelimiterLayout_ReportsLine(string code, int expectedLine, string messagePart)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));

        Assert.Equal(expectedLine, error.Position.Line);
        Assert.Contains(messagePart, error.Message);
    }

    [Fact]
    public void RawTemplate_MapsInterpolationErrorToOriginalLine()
    {
        var code = "x <- 1\nt <- $\"\"\"\n    ok\n    {missing:Q}\n    \"\"\"";

        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));

        Assert.Equal(4, error.Position.Line);
    }

    [Fact]
    public void RawTemplate_DedentThenParsesInterpolationAndEscapes()
    {
        var expression = Assert.IsType<StringTemplateValue>(
            ParseAssignedExpression("x <- 1\nt <- $\"\"\"\n    value={x:F2}\n    brace={{ok}}\n    \"\"\""));

        Assert.True(expression.IsRaw);
        var interpolated = expression.ExpressionList.Single(e => e is not ScalarLiteralExpression);
        Assert.Equal("F2", SpecFor(expression, interpolated)!.Format);
        var literalParts = expression.ExpressionList.OfType<ScalarLiteralExpression>().ToArray();
        Assert.NotEmpty(literalParts);
        Assert.All(literalParts, part => Assert.Equal(LiteralKind.RawString, part.Kind));
    }

    [Fact]
    public void DslRawBlock_PreservesPipeAndTemplateBraces()
    {
        var code = "piece <- dsl se \"\"\"\nfilter |> map {{raw}}\n\"\"\"\n";

        var expression = ParseAssignedExpression(code);
        var dsl = Assert.IsType<DslExpression>(expression);

        Assert.Equal("filter |> map {{raw}}\n", dsl.Body);
    }
}
