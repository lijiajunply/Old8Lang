using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Expressions;

public class LogicalPrecedenceTests
{
    [Theory]
    [InlineData("a or b and c", LangTokenType.Or, LangTokenType.And)]
    [InlineData("a or b xor c", LangTokenType.Or, LangTokenType.Xor)]
    [InlineData("a xor b and c", LangTokenType.Xor, LangTokenType.And)]
    public void LogicalOperators_RespectPrecedence(string expression, LangTokenType outer, LangTokenType inner)
    {
        var program = ParserTestHost.Parse($"result <- {expression}");
        var assignment = Assert.IsType<SetStatement>(program[0]);
        var root = Assert.IsType<Operation>(assignment.Value);

        Assert.Equal(outer, root.Opera);
        Assert.Equal(inner, Assert.IsType<Operation>(root.Right).Opera);
    }

    [Fact]
    public void SameOperator_IsLeftAssociative()
    {
        var program = ParserTestHost.Parse("result <- a xor b xor c");
        var assignment = Assert.IsType<SetStatement>(program[0]);
        var root = Assert.IsType<Operation>(assignment.Value);

        Assert.Equal(LangTokenType.Xor, root.Opera);
        Assert.Equal(LangTokenType.Xor, Assert.IsType<Operation>(root.Left).Opera);
    }
}
