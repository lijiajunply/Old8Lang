using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Functions;

/// <summary>
/// 装饰器 IL 模式测试
/// </summary>
[Collection("Sequential")]
public class DecoratorCompilerRetainedTests
{
    #region 基础功能测试





    #endregion

    #region 高级功能测试




    #endregion

    #region 边界测试





    #endregion

    #region 错误测试

    [Fact]
    public void Compiler_DecoratorNotReturningFunction_ThrowsError()
    {
        // Arrange
        var code = @"
            func badDecorator(f:object) -> object {
                return 123  // 返回非函数值
            }

            @badDecorator
            func test(x:int) -> int {
                return x
            }

            result:int <- test(5)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);

        // Assert - 编译期应用装饰器时即校验返回值必须是函数（统一报 TYPE_ERROR）
        Assert.Throws<TypeError>(() =>
            Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter));
    }

    [Fact]
    public void Compiler_UndefinedDecorator_ThrowsCompileError()
    {
        // Arrange
        var code = @"
            @nonexistent
            func test(x:int) -> int {
                return x
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);

        // Assert
        Assert.Throws<NameError>(() => Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter));
    }

    [Fact]
    public void Compiler_DecoratorWithArgumentsNotReturningFunction_ThrowsError()
    {
        // Arrange
        var code = @"
            func badDecorator(timeout:int) -> object {
                return 123  // 应该返回一个接受函数的函数
            }

            @badDecorator(timeout: 60)
            func test(x:int) -> int {
                return x
            }

            result:int <- test(5)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);

        // Assert - 编译期应用装饰器时即校验返回值必须是函数（统一报 TYPE_ERROR）
        Assert.Throws<TypeError>(() =>
            Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter));
    }

    #endregion

    #region 集成测试



    [Fact]
    public void Compiler_DecoratorWithVoidFunction_CompilesAndRuns()
    {
        // Arrange
        var code = @"
            counter:int <- 0

            func decorator(f:object) -> object {
                wrapper <- (x:int) -> {
                    counter <- counter + 1
                    f(x)
                }
                return wrapper
            }

            @decorator
            func increment(x:int) -> void {
                counter <- counter + x
            }

            increment(5)
            Assert.Equal(6, counter)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    #endregion

    #region 类型系统测试

    [Fact]
    public void Compiler_DecoratorWithTypeAnnotations_CompilesCorrectly()
    {
        // Arrange
        var code = @"
            func typed_decorator(f:object) -> object {
                wrapper <- (x:int) -> {
                    result:int <- f(x)
                    return result * 2
                }
                return wrapper
            }

            @typed_decorator
            func getValue(x:int) -> int {
                return x
            }

            result:int <- getValue(5)
            Assert.Equal(10, result)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void Compiler_DecoratorChangingReturnType_CompilesWithCorrectType()
    {
        // Arrange
        var code = @"
            func to_string_decorator(f:object) -> object {
                wrapper <- (x:int) -> {
                    result:int <- f(x)
                    return ""Result: "" + result.ToStr()
                }
                return wrapper
            }

            @to_string_decorator
            func calculate(x:int) -> int {
                return x * 2
            }

            result:string <- calculate(5)
            Assert.Equal(""Result: 10"", result)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    #endregion
}
