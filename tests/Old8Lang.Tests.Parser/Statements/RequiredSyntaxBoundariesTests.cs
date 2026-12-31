using Old8Lang.Error;

namespace Old8Lang.Tests.Parser.Statements;

public class RequiredSyntaxBoundariesTests
{
    [Theory]
    [InlineData("async func f() { async scope PrintLine(1) }", "必须使用花括号")]
    [InlineData("func f<>() { return 1 }", "泛型参数列表不能为空")]
    public void MissingScopeBlockOrGenericParameter_IsRejected(string source, string expectedMessage)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(source));

        Assert.Contains(expectedMessage, error.OriginalMessage);
    }
}
