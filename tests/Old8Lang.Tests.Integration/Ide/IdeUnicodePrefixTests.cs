using Old8Lang.Ide.Core.Documents;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeUnicodePrefixTests
{
    [Fact]
    public void IdentifierPrefixIncludesCjkLettersDigitsAndUnderscore()
    {
        const string text = "值 <- 变量_2";
        var prefix = Old8EditContext.GetIdentifierPrefix(text, text.Length);

        Assert.Equal("变量_2", prefix.Text);
        Assert.Equal(text.Length - "变量_2".Length, prefix.StartOffset);
        Assert.True(Old8EditContext.IsIdentifierPart('变'));
        Assert.True(Old8EditContext.IsIdentifierPart('2'));
        Assert.True(Old8EditContext.IsIdentifierPart('_'));
        Assert.False(Old8EditContext.IsIdentifierPart('。'));
        Assert.False(Old8EditContext.IsIdentifierPart(' '));
    }

    [Fact]
    public void EscapedStringAndCommentsSuppressUntilTheirActualEnd()
    {
        var stringText = "x <- \"a\\\"b\"";
        var insideString = stringText.IndexOf("b", StringComparison.Ordinal);
        Assert.True(Old8EditContext.IsInCommentOrString(stringText, insideString));
        Assert.False(Old8EditContext.IsInCommentOrString(stringText, stringText.Length));

        var afterNewline = "// 变量\n值";
        Assert.True(Old8EditContext.IsInCommentOrString(afterNewline, 4));
        Assert.False(Old8EditContext.IsInCommentOrString(afterNewline, afterNewline.Length));

        var block = "/* 变量 */ 值";
        Assert.True(Old8EditContext.IsInCommentOrString(block, 5));
        Assert.False(Old8EditContext.IsInCommentOrString(block, block.Length));
    }

    [Fact]
    public void DslBodyAllowsPluginCompletionWhileRawStringsStaySuppressed()
    {
        const string dsl = "piece <- dsl edit \"\"\"\nok bad\n\"\"\"\n";
        Assert.False(Old8EditContext.IsInCommentOrString(dsl, dsl.IndexOf("ok", StringComparison.Ordinal)));
        Assert.False(Old8EditContext.IsInCommentOrString(dsl, dsl.IndexOf("bad", StringComparison.Ordinal)));
        Assert.False(Old8EditContext.IsInCommentOrString(dsl, dsl.Length));
        Assert.True(Old8EditContext.IsInDslBody(dsl, dsl.IndexOf("ok", StringComparison.Ordinal)));
        Assert.True(Old8EditContext.IsInDslBody(dsl, dsl.IndexOf("bad", StringComparison.Ordinal) + 3));
        Assert.False(Old8EditContext.IsInDslBody(dsl, dsl.Length));

        const string crlf = "piece <- dsl edit \"\"\"\r\n值\r\n\"\"\"\r\n";
        Assert.False(Old8EditContext.IsInCommentOrString(crlf, crlf.IndexOf("值", StringComparison.Ordinal)));

        const string raw = "text <- \"\"\"\nraw value\n\"\"\"\n";
        Assert.True(Old8EditContext.IsInCommentOrString(raw, raw.IndexOf("value", StringComparison.Ordinal)));
        Assert.False(Old8EditContext.IsInDslBody(raw, raw.IndexOf("value", StringComparison.Ordinal)));
        Assert.False(Old8EditContext.IsInCommentOrString(raw, raw.Length));

        const string unterminated = "piece <- dsl edit \"\"\"\nok";
        Assert.True(Old8EditContext.IsInCommentOrString(unterminated, unterminated.Length));
    }
}
