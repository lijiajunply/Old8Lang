using Old8Lang.Error;

namespace Old8Lang.Tests.Parser.Statements;

public class LocalClassDeclarationTests
{
    [Theory]
    [InlineData("func f() { class C {} }")]
    [InlineData("class Outer { func f() { class C {} } }")]
    [InlineData("f <- () -> { class C {} }")]
    [InlineData("func f() { if true { abstract class C {} } }")]
    public void ClassInsideFunction_IsRejected(string source)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(source));
        Assert.Contains("类", error.Message);
    }
}
