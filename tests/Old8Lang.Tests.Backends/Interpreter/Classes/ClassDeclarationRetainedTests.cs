using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Interpreter.Classes;

/// <summary>
/// 类声明解释模式测试
/// </summary>
[Collection("Sequential")]
public class ClassDeclarationRetainedTests
{












    [Fact]
    public void ClassDeclaration_WithOverloadedMethods_SelectsCorrectly()
    {
        // Arrange
        var code = @"
            class MathHelper {
                func add(a) {
                    return a + 10
                }

                func add(a, b) {
                    return a + b
                }

                func add(a, b, c) {
                    return a + b + c
                }
            }

            helper <- MathHelper()
            result1 <- helper.add(5)
            result2 <- helper.add(3, 7)
            result3 <- helper.add(1, 2, 3)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result1 = interpreter.Manager.GetValue(new LangId("result1"));
        var result2 = interpreter.Manager.GetValue(new LangId("result2"));
        var result3 = interpreter.Manager.GetValue(new LangId("result3"));

        Assert.NotNull(result1);
        Assert.NotNull(result2);
        Assert.NotNull(result3);

        Assert.IsType<IntLangValue>(result1);
        Assert.IsType<IntLangValue>(result2);
        Assert.IsType<IntLangValue>(result3);

        Assert.Equal(15, ((IntLangValue)result1).Value); // 5 + 10
        Assert.Equal(10, ((IntLangValue)result2).Value); // 3 + 7
        Assert.Equal(6, ((IntLangValue)result3).Value); // 1 + 2 + 3
    }

    [Fact]
    public void ClassDeclaration_WithNestedClasses_HandlesCorrectly()
    {
        // Arrange
        var code = @"
            class Outer {
                public value <- 0

                class Inner {
                    public innerValue <- 100

                    func getValue() {
                        return innerValue
                    }
                }

                func createInner() -> Inner {
                    return Inner()
                }
            }

            outer <- Outer()
            outer.value <- 50
            inner <- outer.createInner()

            outerResult <- outer.value
            innerResult <- inner.getValue()
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var outerResult = interpreter.Manager.GetValue(new LangId("outerResult"));
        var innerResult = interpreter.Manager.GetValue(new LangId("innerResult"));

        Assert.NotNull(outerResult);
        Assert.NotNull(innerResult);

        Assert.IsType<IntLangValue>(outerResult);
        Assert.IsType<IntLangValue>(innerResult);

        Assert.Equal(50, ((IntLangValue)outerResult).Value);
        Assert.Equal(100, ((IntLangValue)innerResult).Value);
    }


}