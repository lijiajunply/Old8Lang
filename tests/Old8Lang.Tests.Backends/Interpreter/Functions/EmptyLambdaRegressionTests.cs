using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Interpreter.Functions;

/// <summary>
/// `() -> void` 空 Lambda 形态仅解释器可执行，IL/VM 把 void 当未声明名称报错；
/// 该差异未在 MODE_SUPPORT 登记（见 changes/Todo.md），裁决前保留解释器回归。
/// </summary>
public class EmptyLambdaRegressionTests
{
    [Fact]
    public void Lambda_EmptyLambda_WorksCorrectly()
    {
        // Arrange
        var code = @"
            doNothing <- () -> void
            counter <- 0
            doNothing()
            result <- counter
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<IntLangValue>(result);
        Assert.Equal(0, ((IntLangValue)result).Value);
    }
}
