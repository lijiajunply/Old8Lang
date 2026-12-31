using Old8Lang.Error;

namespace Old8Lang.Tests.Parser.Statements;

public class YieldScopeTests
{
    [Theory]
    [InlineData("yield 1")]
    [InlineData("if true { yield 1 }")]
    public void YieldOutsideFunctionOrStream_IsRejected(string source)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(source));

        Assert.Contains("yield 只能", error.OriginalMessage);
    }

    [Theory]
    [InlineData("func f() { yield 1 }")]
    [InlineData("stream <- async { yield 1 }")]
    public void YieldInFunctionOrAsyncStream_IsAccepted(string source)
    {
        var program = ParserTestHost.Parse(source);

        Assert.Equal(1, program.Total);
    }
}
