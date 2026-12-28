using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;

namespace Old8Lang.Tests.Parser.Declarations;

public class NamedArgumentShorthandParserTests
{
    [Theory]
    [InlineData("label(name:)")]
    [InlineData("label(name: // caller binding\n)")]
    public void Shorthand_UsesOrdinaryIdentifierAtLabelPosition(string call)
    {
        var source = "value <- " + call;
        var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
        var assignment = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        var invocation = Assert.IsType<CallExpression>(assignment.Value);
        var argument = Assert.Single(invocation.NamedArguments);
        var value = Assert.IsType<LangId>(argument.Value);
        Assert.Equal("name", argument.Name);
        Assert.Equal("name", value.IdName);
        Assert.Equal(argument.Position, value.Position);
        Assert.True(argument.IsShorthand);
    }

    [Fact]
    public void FormerMissingValueBeforeComma_IsNowShorthand()
    {
        const string source = "result <- test(a: , b: 2)";
        var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
        var assignment = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        var call = Assert.IsType<CallExpression>(assignment.Value);
        Assert.Equal(2, call.NamedArguments.Count);
        var first = call.NamedArguments[0];
        Assert.Equal("a", first.Name);
        Assert.Equal("a", Assert.IsType<LangId>(first.Value).IdName);
        Assert.Equal(first.Position, first.Value.Position);
        Assert.True(first.IsShorthand);
        Assert.False(call.NamedArguments[1].IsShorthand);
    }

    [Theory]
    [InlineData("label(name:,)")]
    [InlineData("label(_:) ")]
    [InlineData("label(name:, 1)")]
    public void InvalidBoundary_RetainsSyntaxError(string source)
    {
        var error = Assert.Throws<SyntaxError>(() =>
            new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram());
        Assert.Equal("SYNTAX_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Equal(1, error.Position.Line);
    }

    [Fact]
    public void ExplicitCrossLineValue_RemainsExplicit()
    {
        const string source = "value <- label(name: // explicit\n userName)";
        var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
        var assignment = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        var call = Assert.IsType<CallExpression>(assignment.Value);
        var argument = Assert.Single(call.NamedArguments);
        Assert.Equal("userName", Assert.IsType<LangId>(argument.Value).IdName);
        Assert.False(argument.IsShorthand);
    }

    [Fact]
    public void TernaryAndDictionaryValues_RemainExplicitExpressions()
    {
        const string source = "value <- label(name: true ? userName : other, data: {\"k\": value})";
        var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
        var assignment = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        var call = Assert.IsType<CallExpression>(assignment.Value);
        Assert.Equal(2, call.NamedArguments.Count);
        Assert.All(call.NamedArguments, argument => Assert.False(argument.IsShorthand));
        Assert.IsType<DictionaryLiteralExpression>(call.NamedArguments[1].Value);
    }
}
