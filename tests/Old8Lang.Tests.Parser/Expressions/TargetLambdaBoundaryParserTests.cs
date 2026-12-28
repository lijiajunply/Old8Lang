using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;

namespace Old8Lang.Tests.Parser.Expressions;

public class TargetLambdaBoundaryParserTests
{
    [Theory]
    [InlineData("x", null)]
    [InlineData("x:int", "int")]
    public void TargetAnnotation_DoesNotRewriteSourceParameter(string parameter, string? annotation)
    {
        var source = $"square:(int) -> int <- ({parameter}) -> x * x";
        var parser = new LangParser.LangParser(ParserTestHost.Tokenize(source), source);
        var program = parser.ParseProgram();
        var assignment = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        Assert.Equal("(int)->int", assignment.Id!.AssumptionType?.Replace(" ", ""));
        var lambda = Assert.IsType<LambdaExpression>(assignment.Value);
        var argument = Assert.Single(lambda.Parameters);
        Assert.Equal("x", argument.IdName);
        Assert.Equal(annotation, string.IsNullOrEmpty(argument.AssumptionType) ? null : argument.AssumptionType);
        Assert.Equal(1, argument.Position.Line);
    }
}
