using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Expressions;

public class AwaitPrecedenceTests
{
    [Theory]
    [InlineData("await fetch() + 1", LangTokenType.Plus)]
    [InlineData("await fetch() < 5", LangTokenType.LessThan)]
    [InlineData("await fetch() ^ 2", LangTokenType.Caret)]
    public void Await_BindsBeforeBinaryOperator(string expression, LangTokenType expectedOperator)
    {
        var program = ParserTestHost.Parse($"result <- {expression}");
        var assignment = Assert.IsType<SetStatement>(program[0]);
        var operation = Assert.IsType<Operation>(assignment.Value);

        Assert.Equal(expectedOperator, operation.Opera);
        var awaited = Assert.IsType<AwaitExpression>(operation.Left);
        Assert.IsType<CallExpression>(awaited.Expression);
    }

    [Fact]
    public void Await_IncludesIndexInOperand()
    {
        var program = ParserTestHost.Parse("result <- await tasks[0] + 1");
        var operation = Assert.IsType<Operation>(Assert.IsType<SetStatement>(program[0]).Value);
        var awaited = Assert.IsType<AwaitExpression>(operation.Left);

        Assert.IsType<IndexExpression>(awaited.Expression);
    }
}
