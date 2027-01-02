using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Statements;

public class CompoundAssignmentAndSafeIndexParserTests
{
    [Theory]
    [InlineData("a ??<- 1", LangTokenType.NullishCoalescingAssignment, "??<-")]
    [InlineData("a +<- 1", LangTokenType.PlusAssignment, "+<-")]
    [InlineData("a -<- 1", LangTokenType.MinusAssignment, "-<-")]
    [InlineData("a *<- 1", LangTokenType.StarAssignment, "*<-")]
    [InlineData("a /<- 1", LangTokenType.SlashAssignment, "/<-")]
    [InlineData("a %<- 1", LangTokenType.PercentAssignment, "%<-")]
    public void Tokenize_CompoundAssignmentUsesLongestMatch(string code, LangTokenType expected, string spelling)
    {
        var tokens = ParserTestHost.Tokenize(code);
        Assert.Equal(expected, tokens[1].Type);
        Assert.Equal(spelling, tokens[1].Value);
        Assert.DoesNotContain(tokens, token => token.Type == LangTokenType.Assignment);
        Assert.DoesNotContain(tokens, token => token.Type == LangTokenType.LessThan);
    }

    [Theory]
    [InlineData("a ??< 1")]
    [InlineData("a +< 1")]
    [InlineData("a -< 1")]
    [InlineData("a *< 1")]
    [InlineData("a /< 1")]
    [InlineData("a %< 1")]
    public void Parse_OldCompoundAssignmentSpellingIsNoLongerAccepted(string code)
    {
        Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(code));
    }

    [Theory]
    [InlineData("a +<- -1")]
    [InlineData("a -<- -1")]
    [InlineData("a *<- -1")]
    [InlineData("a /<- -1")]
    [InlineData("a %<- -1")]
    [InlineData("a ??<- -1")]
    public void Parse_CompoundAssignmentAcceptsSpacedNegativeRhs(string code)
    {
        var program = ParserTestHost.Parse(code);
        var block = Assert.IsType<BlockStatement>(Assert.Single(program.OtherStatements));
        Assert.NotEmpty(block.OtherStatements);
    }

    [Theory]
    [InlineData("a+<-1", LangTokenType.PlusAssignment, "1")]
    [InlineData("a+<--1", LangTokenType.PlusAssignment, "-1")]
    [InlineData("a-<-1", LangTokenType.MinusAssignment, "1")]
    [InlineData("a-<--1", LangTokenType.MinusAssignment, "-1")]
    [InlineData("a*<-1", LangTokenType.StarAssignment, "1")]
    [InlineData("a*<--1", LangTokenType.StarAssignment, "-1")]
    [InlineData("a/<-1", LangTokenType.SlashAssignment, "1")]
    [InlineData("a/<--1", LangTokenType.SlashAssignment, "-1")]
    [InlineData("a%<-1", LangTokenType.PercentAssignment, "1")]
    [InlineData("a%<--1", LangTokenType.PercentAssignment, "-1")]
    [InlineData("a??<-1", LangTokenType.NullishCoalescingAssignment, "1")]
    [InlineData("a??<--1", LangTokenType.NullishCoalescingAssignment, "-1")]
    public void Tokenize_CompoundAssignmentAdjacentNegativeBoundary(
        string code, LangTokenType expected, string expectedRhs)
    {
        var tokens = ParserTestHost.Tokenize(code);
        Assert.Equal(LangTokenType.Identifier, tokens[0].Type);
        Assert.Equal(expected, tokens[1].Type);
        Assert.Equal(LangTokenType.Number, tokens[2].Type);
        Assert.Equal(expectedRhs, tokens[2].Value);
        Assert.Equal(3, tokens.Count(t => t.Type != LangTokenType.EndOfFile));
    }

    [Fact]
    public void Tokenize_ArrowAssignmentRemainsSingleToken()
    {
        var tokens = ParserTestHost.Tokenize("a <- 1");
        Assert.Equal(LangTokenType.Assignment, tokens[1].Type);
        Assert.DoesNotContain(tokens, token => token.Type == LangTokenType.MinusAssignment);
        Assert.DoesNotContain(tokens, token => token.Type == LangTokenType.PlusAssignment);
    }

    [Fact]
    public void Parse_CompoundAssignmentLowersToBlockWithHiddenTemps()
    {
        var program = ParserTestHost.Parse("a +<- 1");
        var block = Assert.IsType<BlockStatement>(Assert.Single(program.OtherStatements));
        Assert.True(block.OtherStatements.Count >= 2);
        var temp = Assert.IsType<SetStatement>(block.OtherStatements[0]);
        Assert.NotNull(temp.Id);
        Assert.StartsWith("<>__o8_compound_", temp.Id!.IdName);
        var writeback = Assert.IsType<SetStatement>(block.OtherStatements[^1]);
        Assert.Equal("a", writeback.Id?.IdName);
    }

    [Fact]
    public void Parse_CompoundAssignmentTempNames_AreDeterministicAcrossRepeatedParses()
    {
        const string code = "a +<- 1";
        var first = ParserTestHost.Parse(code);
        var second = ParserTestHost.Parse(code);

        static string FirstTemp(BlockStatement program)
        {
            var block = Assert.IsType<BlockStatement>(Assert.Single(program.OtherStatements));
            var temp = Assert.IsType<SetStatement>(block.OtherStatements[0]);
            return temp.Id!.IdName;
        }

        Assert.Equal(FirstTemp(first), FirstTemp(second));
        Assert.Equal("<>__o8_compound_1", FirstTemp(first));
    }

    [Fact]
    public void Parse_CompoundAssignmentTempNames_AreUniqueWithinDocument()
    {
        var program = ParserTestHost.Parse("""
            a +<- 1
            b *<- 2
            c -<- 3
            """);

        var names = new List<string>();
        void Collect(OldStatement statement)
        {
            if (statement is SetStatement { Id: { } id } && id.IdName.StartsWith("<>__o8_compound_", StringComparison.Ordinal))
            {
                names.Add(id.IdName);
                return;
            }

            for (var i = 0; i < statement.Count; i++)
            {
                var child = statement[i];
                if (child is not null && !ReferenceEquals(child, statement))
                {
                    Collect(child);
                }
            }
        }

        foreach (var statement in program.OtherStatements)
        {
            Collect(statement);
        }

        Assert.Equal(["<>__o8_compound_1", "<>__o8_compound_2", "<>__o8_compound_3"], names);

        var nullish = ParserTestHost.Parse("c ??<- Load()");
        var nullishBlock = Assert.IsType<BlockStatement>(Assert.Single(nullish.OtherStatements));
        var oldTemp = Assert.IsType<SetStatement>(nullishBlock.OtherStatements[0]);
        var resultTemp = Assert.IsType<SetStatement>(nullishBlock.OtherStatements[1]);
        Assert.Equal("<>__o8_compound_1", oldTemp.Id?.IdName);
        Assert.Equal("<>__o8_compound_2", resultTemp.Id?.IdName);
    }

    [Fact]
    public void Parse_NullishCompoundAssignmentLowersConditionalWriteback()
    {
        var program = ParserTestHost.Parse("a ??<- Load()");
        var block = Assert.IsType<BlockStatement>(Assert.Single(program.OtherStatements));
        Assert.Contains(block.OtherStatements, statement => statement is IfStatement);
    }

    [Theory]
    [InlineData("box.value +<- 1")]
    [InlineData("box.items[0] +<- 1")]
    [InlineData("Stat.n +<- 1")]
    [InlineData("box.value ??<- 1")]
    [InlineData("box.items[0] ??<- 1")]
    [InlineData("Stat.n ??<- 1")]
    [InlineData("box.value -<- 1")]
    [InlineData("box.value *<- 1")]
    [InlineData("box.value /<- 1")]
    [InlineData("box.value %<- 1")]
    public void Parse_CompoundAssignmentWritableTargets(string code)
    {
        var program = ParserTestHost.Parse(code);
        var block = Assert.IsType<BlockStatement>(Assert.Single(program.OtherStatements));
        Assert.NotEmpty(block.OtherStatements);
    }

    [Theory]
    [InlineData("_ +<- 1")]
    [InlineData("a?.b +<- 1")]
    [InlineData("a?[0] <- 3")]
    [InlineData("xs?[0:1]")]
    [InlineData("xs[0:1] +<- 1")]
    [InlineData("a[0][1] +<- 1")]
    [InlineData("123 +<- 1")]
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
    [InlineData("flag ?\n[1] :\n[2]")]
    public void Parse_OldTernaryFormsRemainTernary(string code)
    {
        var program = ParserTestHost.Parse($"v <- {code}");
        var set = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        Assert.IsType<TernaryExpression>(set.Value);
    }

    [Fact]
    public void Tokenize_QuestionMarkOperatorsKeepExistingLongestMatch()
    {
        var nullishAssign = ParserTestHost.Tokenize("a ??<- 1");
        Assert.Equal(LangTokenType.NullishCoalescingAssignment, nullishAssign[1].Type);
        Assert.Equal("??<-", nullishAssign[1].Value);
        Assert.DoesNotContain(nullishAssign, token => token.Type == LangTokenType.Minus);
        Assert.DoesNotContain(nullishAssign, token => token.Type == LangTokenType.Assignment);
        Assert.DoesNotContain(nullishAssign, token => token.Type == LangTokenType.NullishCoalescing);

        var nullishAssignNegative = ParserTestHost.Tokenize("a ??<- -1");
        Assert.Equal(LangTokenType.NullishCoalescingAssignment, nullishAssignNegative[1].Type);
        Assert.Equal(LangTokenType.Number, nullishAssignNegative[2].Type);
        Assert.Equal("-1", nullishAssignNegative[2].Value);

        Assert.Equal(LangTokenType.QuestionLeftBracket, ParserTestHost.Tokenize("xs?[0]")[1].Type);
        Assert.Equal(LangTokenType.QuestionDot, ParserTestHost.Tokenize("a?.b")[1].Type);
        Assert.Equal(LangTokenType.NullishCoalescing, ParserTestHost.Tokenize("a ?? b")[1].Type);
        Assert.Equal(LangTokenType.Question, ParserTestHost.Tokenize("a ? b : c")[1].Type);
        Assert.Equal(LangTokenType.NullishCoalescing, ParserTestHost.Tokenize("a ??< 1")[1].Type);
        Assert.Equal(LangTokenType.LessThan, ParserTestHost.Tokenize("a ??< 1")[2].Type);
    }

    [Fact]
    public void Parse_QuestionMarkSafeAccessAndTernaryAcrossNewlines()
    {
        var program = ParserTestHost.Parse("""
            v <- a
                ?.b
                ?.c
            w <- xs?[0]
            t <- flag
                ? left
                : right
            n <- a ??
                b
            """);
        Assert.Equal(4, program.OtherStatements.Count);
        var v = Assert.IsType<SetStatement>(program.OtherStatements[0]);
        Assert.IsType<Operation>(v.Value);
        var w = Assert.IsType<SetStatement>(program.OtherStatements[1]);
        Assert.True(Assert.IsType<IndexExpression>(w.Value).IsSafe);
        var t = Assert.IsType<SetStatement>(program.OtherStatements[2]);
        Assert.IsType<TernaryExpression>(t.Value);
        var n = Assert.IsType<SetStatement>(program.OtherStatements[3]);
        Assert.IsType<Operation>(n.Value);

        // 换行开头的 ?[ 不视为上一行的安全索引后缀（避免吞掉下一行语句）。
        var error = Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse("""
            w <- xs
                ?[0]
            """));
        Assert.Contains("?[", error.Message);
    }

    [Theory]
    [InlineData("func f():Result<int, string> { v <-? x }")]
    [InlineData("func f():Result<int, string> { v <-? (Read()) }")]
    [InlineData("func f():Result<int, string> { v:Result<int, string> <-? x }")]
    public void Parse_ResultPropagationAssignmentParsesInSyncFunction(string code)
    {
        var program = ParserTestHost.Parse(code);
        var function = Assert.IsType<FuncInit>(Assert.Single(program.OtherStatements.Concat(program.ImportStatements)));
        var body = Assert.IsType<BlockStatement>(function.Syntax.Body);
        var assignment = Assert.IsType<SetStatement>(Assert.Single(body.OtherStatements));
        Assert.IsType<ResultPropagationExpression>(assignment.Value);
    }

    [Theory]
    [InlineData("v <- x?")]
    [InlineData("func f():Result<int, string> { v <- x? }")]
    [InlineData("func f():Result<int, string> { v <- (Read())? }")]
    [InlineData("value?")]
    [InlineData("func f():Result<int, string> { return x? }")]
    [InlineData("func f():Result<int, string> { v <- flag ? x? : y }")]
    public void Parse_LegacyPostfixPropagationIsRejectedWithoutMigrationHint(string code)
    {
        var error = Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.DoesNotContain("<-?", error.Message);
        Assert.DoesNotContain("迁移", error.Message);
    }

    [Theory]
    [InlineData("v <-? x")]
    [InlineData("_ <-? x")]
    [InlineData("func f():Result<int, string> { _ <-? x }")]
    [InlineData("func f():Result<int, string> { a.b <-? x }")]
    [InlineData("func f():Result<int, string> { a[0] <-? x }")]
    [InlineData("func f():Result<int, string> { [a, b] <-? x }")]
    [InlineData("func f():Result<int, string> { [a, ..rest] <-? x }")]
    [InlineData("func f():Result<int, string> { {a} <-? x }")]
    [InlineData("func f():Result<int, string> { (a, b) <-? x }")]
    [InlineData("func f():Result<int, string> { defer { v <-? x } }")]
    [InlineData("func f():Result<int, string> { try { } finally { v <-? x } }")]
    [InlineData("func f():Result<int, string> { g <- () -> { v <-? x } }")]
    [InlineData("func f():Result<int, string> { yield x\n v <-? x }")]
    [InlineData("func f():Result<int, string> { v <-? x\n yield x }")]
    [InlineData("func f():Result<int, string> { v <-? flag ? x? : y }")]
    public void Parse_ResultPropagationRejectedForInvalidTargetOrContext(string code)
    {
        var error = Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Equal("SYNTAX_ERROR", ((Old8Exception)error).ErrorCode);
    }
}
