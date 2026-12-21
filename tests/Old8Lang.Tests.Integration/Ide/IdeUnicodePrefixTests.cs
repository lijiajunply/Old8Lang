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
        Assert.Equal(true, Old8EditContext.IsIdentifierPart('变'));
        Assert.Equal(true, Old8EditContext.IsIdentifierPart('2'));
        Assert.Equal(true, Old8EditContext.IsIdentifierPart('_'));
        Assert.Equal(false, Old8EditContext.IsIdentifierPart('。'));
        Assert.Equal(false, Old8EditContext.IsIdentifierPart(' '));
    }

    [Fact]
    public void EscapedStringAndCommentsSuppressUntilTheirActualEnd()
    {
        var stringText = "x <- \"a\\\"b\"";
        var insideString = stringText.IndexOf("b", StringComparison.Ordinal);
        Assert.Equal(true, Old8EditContext.IsInCommentOrString(stringText, insideString));
        Assert.Equal(false, Old8EditContext.IsInCommentOrString(stringText, stringText.Length));

        var afterNewline = "// 变量\n值";
        Assert.Equal(true, Old8EditContext.IsInCommentOrString(afterNewline, 4));
        Assert.Equal(false, Old8EditContext.IsInCommentOrString(afterNewline, afterNewline.Length));

        var block = "/* 变量 */ 值";
        Assert.Equal(true, Old8EditContext.IsInCommentOrString(block, 5));
        Assert.Equal(false, Old8EditContext.IsInCommentOrString(block, block.Length));
    }
}
