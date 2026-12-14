using Old8Lang.LangParser;
using Xunit;

namespace Old8Lang.Tests.Parser.Lexing;

/// <summary>
/// 固定文档注释插入 Token 流的绑定顺序，供 4b 合并优化对照。
/// </summary>
[Collection("Sequential")]
public class DocCommentMergeTests
{
    [Fact]
    public void ConsecutiveDocComments_AttachInSourceOrder()
    {
        const string source = "/// a\n/// b\nfunc f() {}\n";

        var (tokens, _, docs) = LangTokenizer.TokenizeWithDirectivesAndDocs(source);

        Assert.Equal([" a", " b"], docs.Select(t => t.Value));
        Assert.Equal(LangTokenType.DocComment, tokens[0].Type);
        Assert.Equal(" a", tokens[0].Value);
        Assert.Equal(LangTokenType.DocComment, tokens[1].Type);
        Assert.Equal(" b", tokens[1].Value);
        Assert.Equal(LangTokenType.Func, tokens[2].Type);
    }

    [Fact]
    public void SameLineTokens_AttachDocsOnlyToFirstToken()
    {
        const string source = "/// doc\na <- 1; b <- 2\n";

        var (tokens, _, _) = LangTokenizer.TokenizeWithDirectivesAndDocs(source);

        var docIndexes = tokens.Select((t, i) => (t, i))
            .Where(x => x.t.Type == LangTokenType.DocComment)
            .Select(x => x.i)
            .ToArray();
        Assert.Single(docIndexes);
        Assert.Equal("a", tokens[docIndexes[0] + 1].Value);
    }

    [Fact]
    public void DisconnectedDocGroup_StaysUnbound()
    {
        const string source = "/// d1\n\n/// d2\na <- 1\n";

        var (tokens, _, docs) = LangTokenizer.TokenizeWithDirectivesAndDocs(source);

        Assert.Equal([" d1", " d2"], docs.Select(t => t.Value));
        Assert.DoesNotContain(tokens, t => t.Type == LangTokenType.DocComment);
        Assert.Equal("a", tokens[0].Value);
    }

    [Fact]
    public void TrailingDocComments_AreNotMerged()
    {
        const string source = "a <- 1\n/// tail\n";

        var (tokens, _, docs) = LangTokenizer.TokenizeWithDirectivesAndDocs(source);

        Assert.Single(docs);
        Assert.DoesNotContain(tokens, t => t.Type == LangTokenType.DocComment);
    }
}
