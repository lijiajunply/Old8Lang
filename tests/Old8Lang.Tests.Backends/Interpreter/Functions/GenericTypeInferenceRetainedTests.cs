using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Interpreter.Functions;

/// <summary>
/// 泛型类型推断测试
/// 测试自动从函数调用参数推断泛型类型参数
/// </summary>
public class GenericTypeInferenceRetainedTests
{






    [Fact]
    public void GenericFunction_InferTypeFromVariable()
    {
        // Arrange
        var code = @"
            func identity<T>(value:T) -> T {
                return value
            }

            x <- 100
            // 从变量推断类型
            result <- identity(x)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.IsType<IntLangValue>(result);
        Assert.Equal(100, ((IntLangValue)result!).Value);
    }







}
