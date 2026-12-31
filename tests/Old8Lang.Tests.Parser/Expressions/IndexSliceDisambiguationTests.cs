using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;

namespace Old8Lang.Tests.Parser.Expressions;

public class IndexSliceDisambiguationTests
{
    [Theory]
    [InlineData("[7, 8][(true ? 1 : 0)]")]
    [InlineData("[7, 8][true ? 1 : 0]")]
    [InlineData("[7, 8][choose(name: 1)]")]
    public void NestedColon_DoesNotMakeSlice(string expression)
    {
        var program = ParserTestHost.Parse($"result <- {expression}");
        var assignment = Assert.IsType<SetStatement>(program[0]);

        Assert.IsType<NestedIndexExpression>(assignment.Value);
    }

    [Fact]
    public void TopLevelColon_StillMakesSlice()
    {
        var program = ParserTestHost.Parse("result <- [1, 2, 3][0:2]");
        var assignment = Assert.IsType<SetStatement>(program[0]);

        Assert.IsType<NestedSliceExpression>(assignment.Value);
    }
}
