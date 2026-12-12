using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Interpreter.Functions;

/// <summary>
/// 装饰器解释器模式测试
/// </summary>
[Collection("Sequential")]
public class DecoratorInterpreterRetainedTests
{
    #region 基础功能测试





    #endregion

    #region 高级功能测试





    #endregion

    #region 边界测试





    #endregion

    #region 错误测试

    [Fact]
    public void Interpreter_DecoratorNotReturningFunction_ThrowsError()
    {
        // Arrange
        var code = @"
            func badDecorator(f) {
                return 123  // 返回非函数值
            }

            @badDecorator
            func test(x:int) -> int {
                return x
            }

            result <- test(5)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);

        // Assert
        Assert.Throws<InvalidOperationError>(() => ast.Run(interpreter.Manager));
    }

    [Fact]
    public void Interpreter_DecoratorWithWrongSignature_ThrowsError()
    {
        // Arrange
        var code = @"
            func decorator(f) {
                // 返回的包装函数参数数量不匹配
                wrapper <- () -> {
                    return 42
                }
                return wrapper
            }

            @decorator
            func test(x:int) -> int {
                return x
            }

            result <- test(5)  // 调用时参数不匹配
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);

        // Assert
        Assert.Throws<ArgumentError>(() => ast.Run(interpreter.Manager));
    }

    [Fact]
    public void Interpreter_UndefinedDecorator_ThrowsError()
    {
        // Arrange
        // 由于延迟装饰器应用，未定义的装饰器错误会在函数第一次被调用时抛出
        var code = @"
            @nonexistent
            func test(x:int) -> int {
                return x
            }

            result <- test(5)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);

        // Assert
        Assert.Throws<NameError>(() => ast.Run(interpreter.Manager));
    }

    [Fact]
    public void Interpreter_DecoratorWithArgumentsNotReturningFunction_ThrowsError()
    {
        // Arrange
        var code = @"
            func badDecorator(timeout) {
                return 123  // 应该返回一个接受函数的函数
            }

            @badDecorator(timeout: 60)
            func test(x:int) -> int {
                return x
            }

            result <- test(5)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);

        // Assert
        Assert.Throws<InvalidOperationError>(() => ast.Run(interpreter.Manager));
    }

    #endregion

    #region 集成测试




    #endregion
}
