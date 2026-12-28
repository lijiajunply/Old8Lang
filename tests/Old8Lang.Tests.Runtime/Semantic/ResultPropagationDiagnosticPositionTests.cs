using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Execution;

namespace Old8Lang.Tests.Runtime.Semantic;

public class ResultPropagationDiagnosticPositionTests
{
    [Theory]
    [InlineData("Task<Result<int, string>>", true)]
    [InlineData("Result<int, string>", false)]
    public void InvalidReturnDeclaration_ReportsQuestionPosition(string returnType, bool builtin)
    {
        var targetPosition = new SourcePosition(2, 4);
        var questionPosition = new SourcePosition(2, 35, tokenValue: "?");
        var propagation = new ResultPropagationExpression(new LangId("result", position: new SourcePosition(2, 13)),
            questionPosition);
        var assignment = new SetStatement(new LangId("value", position: targetPosition), propagation, targetPosition);
        var error = Assert.Throws<TypeError>(() => ResultPropagationLowering.Lower(assignment, propagation,
            returnType, targetPosition, builtin));
        Assert.Equal("TYPE_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Equal(questionPosition, error.Position);
    }
}
