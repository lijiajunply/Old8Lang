using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Statement;

[Collection("Sequential")]
public class CompoundAssignmentAndSafeIndexParserTests
{
    [Theory]
    [InlineData("a ??< 1", LangTokenType.NullishCoalescingAssignment)]
    [InlineData("a +< 1", LangTokenType.PlusAssignment)]
    [InlineData("a -< 1", LangTokenType.MinusAssignment)]
    [InlineData("a *< 1", LangTokenType.StarAssignment)]
    [InlineData("a /< 1", LangTokenType.SlashAssignment)]
    [InlineData("a %< 1", LangTokenType.PercentAssignment)]
    public void Tokenize_CompoundAssignmentUsesLongestMatch(string code, LangTokenType expected)
    {
        var tokens = ParserTestHost.Tokenize(code);
        Assert.Equal(expected, tokens[1].Type);
    }

    [Fact]
    public void Tokenize_ArrowAssignmentRemainsSingleToken()
    {
        var tokens = ParserTestHost.Tokenize("a <- 1");
        Assert.Equal(LangTokenType.Assignment, tokens[1].Type);
        Assert.DoesNotContain(tokens, token => token.Type == LangTokenType.MinusAssignment);
    }

    [Fact]
    public void Parse_CompoundAssignmentLowersToBlockWithHiddenTemps()
    {
        var program = ParserTestHost.Parse("a +< 1");
        var block = Assert.IsType<BlockStatement>(Assert.Single(program.OtherStatements));
        Assert.True(block.OtherStatements.Count >= 2);
        var temp = Assert.IsType<SetStatement>(block.OtherStatements[0]);
        Assert.NotNull(temp.Id);
        Assert.StartsWith("<>__o8_compound_", temp.Id!.IdName);
        var writeback = Assert.IsType<SetStatement>(block.OtherStatements[^1]);
        Assert.Equal("a", writeback.Id?.IdName);
    }

    [Fact]
    public void Parse_NullishCompoundAssignmentLowersConditionalWriteback()
    {
        var program = ParserTestHost.Parse("a ??< Load()");
        var block = Assert.IsType<BlockStatement>(Assert.Single(program.OtherStatements));
        Assert.Contains(block.OtherStatements, statement => statement is IfStatement);
    }

    [Theory]
    [InlineData("box.value +< 1")]
    [InlineData("box.items[0] +< 1")]
    [InlineData("Stat.n +< 1")]
    public void Parse_CompoundAssignmentWritableTargets(string code)
    {
        var program = ParserTestHost.Parse(code);
        var block = Assert.IsType<BlockStatement>(Assert.Single(program.OtherStatements));
        Assert.NotEmpty(block.OtherStatements);
    }

    [Theory]
    [InlineData("_ +< 1")]
    [InlineData("a?.b +< 1")]
    [InlineData("a?[0] <- 3")]
    [InlineData("xs?[0:1]")]
    [InlineData("xs[0:1] +< 1")]
    [InlineData("a[0][1] +< 1")]
    [InlineData("123 +< 1")]
    public void Parse_CompoundAssignmentRejectsInvalidTargets(string code)
    {
        Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(code));
    }

    [Fact]
    public void Parse_SafeIndexSetsFlagAndKeepsTargetAndKey()
    {
        var program = ParserTestHost.Parse("v <- xs?[0]");
        var set = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        var index = Assert.IsType<IndexExpression>(set.Value);
        Assert.True(index.IsSafe);
        Assert.Equal("xs", index.Target.IdName);
    }

    [Fact]
    public void Parse_NestedSafeIndexMarksBothLevels()
    {
        var program = ParserTestHost.Parse("v <- people?[0]?[\"name\"]");
        var set = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        var outer = Assert.IsType<NestedIndexExpression>(set.Value);
        Assert.True(outer.IsSafe);
        var inner = Assert.IsType<IndexExpression>(outer.Target);
        Assert.True(inner.IsSafe);
    }

    [Fact]
    public void Parse_SafeIndexDictionaryKey_IsNotTernary()
    {
        var program = ParserTestHost.Parse("d <- { users?[0]: \"val\" }");
        var set = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        var dict = Assert.IsType<DictionaryLiteralExpression>(set.Value);
        var entry = Assert.Single(dict.Entries);
        var key = Assert.IsType<IndexExpression>(entry.Key);
        Assert.True(key.IsSafe);
        Assert.Equal("users", key.Target.IdName);
    }

    [Theory]
    [InlineData("flag?[1]:[2]")]
    [InlineData("flag ? [1] : [2]")]
    public void Parse_OldTernaryFormsRemainTernary(string code)
    {
        var program = ParserTestHost.Parse($"v <- {code}");
        var set = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        Assert.IsType<TernaryExpression>(set.Value);
    }
}
