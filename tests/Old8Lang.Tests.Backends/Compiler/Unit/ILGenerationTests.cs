using Old8Lang.AST.Expression;
using Old8Lang.Compiler.Verification;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Unit;

/// <summary>
/// IL生成模块单元测试
/// </summary>
public class IlGenerationTests
{
    private static string ReadGlobal(LangInterpreter interpreter, string name) =>
        interpreter.Manager.GetValue(new LangId(name))?.ToDisplayString()
        ?? throw new Xunit.Sdk.XunitException($"缺少全局变量 {name}");

    private static string Capture(Action action)
    {
        var writer = new StringWriter();
        var original = TestOutput.Out;
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Replace("\r\n", "\n").Trim();
        }
        finally
        {
            TestOutput.SetOut(original);
        }
    }

    /// <summary>
    /// 测试BlockStatement的IL生成
    /// </summary>
    [Fact]
    public void BlockStatement_GenerateIl_ShouldGenerateCorrectIL()
    {
        // Arrange
        var code = """
                   a <- 123
                   b <- 456
                   c <- a + b
                   """;
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        // Act
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test.old8", interpreter);

        // Assert
        var verifyInterpreter = new LangInterpreter();
        var verifyAst = verifyInterpreter.Build(code);
        var verification = EcmaIlVerificationService.Verify(verifyAst, verifyInterpreter, "test.old8");
        Assert.Empty(verification.Issues);
        compiledAction();
        Assert.Equal("579", ReadGlobal(interpreter, "c"));
    }

    /// <summary>
    /// 测试IfStatement的IL生成
    /// </summary>
    [Fact]
    public void IfStatement_GenerateIl_ShouldGenerateCorrectIL()
    {
        // Arrange
        var code = """

                               a <- 10
                               result <- 0
                               if a > 5 {
                                   result <- 1
                               } else {
                                   result <- 0
                               }
                               PrintLine(result)
                           
                   """;
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        // Act
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test.old8", interpreter);

        // Assert
        var verifyInterpreter = new LangInterpreter();
        var verifyAst = verifyInterpreter.Build(code);
        var verification = EcmaIlVerificationService.Verify(verifyAst, verifyInterpreter, "test.old8");
        Assert.Empty(verification.Issues);
        Assert.Equal("1", Capture(compiledAction));
    }

    /// <summary>
    /// 测试If-elif-else语句的IL生成
    /// </summary>
    [Fact]
    public void IfElseIfStatement_GenerateIl_ShouldGenerateCorrectIL()
    {
        // Arrange
        var code = @"
            a <- 10
            result <- 0
            if a > 15 {
                result <- 2
            } elif a > 5 {
                result <- 1
            } else {
                result <- 0
            }
            PrintLine(result)
        ";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        // Act
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test.old8", interpreter);

        // Assert
        var verifyInterpreter = new LangInterpreter();
        var verifyAst = verifyInterpreter.Build(code);
        var verification = EcmaIlVerificationService.Verify(verifyAst, verifyInterpreter, "test.old8");
        Assert.Empty(verification.Issues);
        Assert.Equal("1", Capture(compiledAction));
    }

    /// <summary>
    /// 测试ForStatement的IL生成
    /// </summary>
    [Fact]
    public void ForStatement_GenerateIl_ShouldGenerateCorrectIL()
    {
        // Arrange
        // 使用Old8Lang支持的for循环语法：for i <- 0, i < 10, i <- i + 1
        var code = @"
            sum <- 0
            for i <- 0, i < 10, i <- i + 1 {
                sum <- sum + i
            }
        ";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        // Act
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test.old8", interpreter);

        // Assert
        var verifyInterpreter = new LangInterpreter();
        var verifyAst = verifyInterpreter.Build(code);
        var verification = EcmaIlVerificationService.Verify(verifyAst, verifyInterpreter, "test.old8");
        Assert.Empty(verification.Issues);
        compiledAction();
        Assert.Equal("45", ReadGlobal(interpreter, "sum"));
    }

    /// <summary>
    /// 测试WhileStatement的IL生成
    /// </summary>
    [Fact]
    public void WhileStatement_GenerateIl_ShouldGenerateCorrectIL()
    {
        // Arrange
        var code = @"
            sum <- 0
            i <- 0
            while i <= 10 {
                sum <- sum + i
                i <- i + 1
            }
        ";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        // Act
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test.old8", interpreter);

        // Assert
        var verifyInterpreter = new LangInterpreter();
        var verifyAst = verifyInterpreter.Build(code);
        var verification = EcmaIlVerificationService.Verify(verifyAst, verifyInterpreter, "test.old8");
        Assert.Empty(verification.Issues);
        compiledAction();
        Assert.Equal("55", ReadGlobal(interpreter, "sum"));
    }

    /// <summary>
    /// 测试SwitchStatement的IL生成
    /// </summary>
    [Fact]
    public void SwitchStatement_GenerateIl_ShouldGenerateCorrectIL()
    {
        // Arrange
        var code = @"
            a <- 2
            switch a {
                case 1 {
                    result <- 10
                }
                case 2 {
                    result <- 20
                }
                case 3 {
                    result <- 30
                }
                default {
                    result <- 0
                }
            }
        ";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        // Act
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test.old8", interpreter);

        // Assert
        var verifyInterpreter = new LangInterpreter();
        var verifyAst = verifyInterpreter.Build(code);
        var verification = EcmaIlVerificationService.Verify(verifyAst, verifyInterpreter, "test.old8");
        Assert.Empty(verification.Issues);
        compiledAction();
        Assert.Equal("20", ReadGlobal(interpreter, "result"));
    }

    /// <summary>
    /// 测试ReturnStatement的IL生成
    /// </summary>
    [Fact]
    public void ReturnStatement_GenerateIl_ShouldGenerateCorrectIL()
    {
        // Arrange
        var code = @"
            func test_return() -> int {
                a <- 123
                return a
            }
            result <- test_return()
        ";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        // Act
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test.old8", interpreter);

        // Assert
        var verifyInterpreter = new LangInterpreter();
        var verifyAst = verifyInterpreter.Build(code);
        var verification = EcmaIlVerificationService.Verify(verifyAst, verifyInterpreter, "test.old8");
        Assert.Empty(verification.Issues);
        compiledAction();
        Assert.Equal("123", ReadGlobal(interpreter, "result"));
    }

    /// <summary>
    /// 测试SetStatement的IL生成
    /// </summary>
    [Fact]
    public void SetStatement_GenerateIl_ShouldGenerateCorrectIL()
    {
        // Arrange
        var code = @"
            a <- 123
            b <- 456
            a <- b
        ";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        // Act
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test.old8", interpreter);

        // Assert
        var verifyInterpreter = new LangInterpreter();
        var verifyAst = verifyInterpreter.Build(code);
        var verification = EcmaIlVerificationService.Verify(verifyAst, verifyInterpreter, "test.old8");
        Assert.Empty(verification.Issues);
        compiledAction();
        Assert.Equal("456", ReadGlobal(interpreter, "a"));
    }

    /// <summary>
    /// 测试函数调用的IL生成
    /// </summary>
    [Fact]
    public void FuncRunStatement_GenerateIl_ShouldGenerateCorrectIL()
    {
        // Arrange
        var code = """
                               func add:int(a:int, b:int) {
                                   return a + b
                               }
                               result <- add(2, 3)
                   """;
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        // Act
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test.old8", interpreter);

        // Assert
        var verifyInterpreter = new LangInterpreter();
        var verifyAst = verifyInterpreter.Build(code);
        var verification = EcmaIlVerificationService.Verify(verifyAst, verifyInterpreter, "test.old8");
        Assert.Empty(verification.Issues);
        compiledAction();
        Assert.Equal("5", ReadGlobal(interpreter, "result"));
    }

    /// <summary>
    /// 测试TryStatement的IL生成
    /// </summary>
    [Fact]
    public void TryStatement_GenerateIl_ShouldGenerateCorrectIL()
    {
        // Arrange
        var code = @"
            a <- 1
            try {
                a <- 10 / 0
            } catch {
                a <- 0
            }
        ";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        // Act
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test.old8", interpreter);

        // Assert
        var verifyInterpreter = new LangInterpreter();
        var verifyAst = verifyInterpreter.Build(code);
        var verification = EcmaIlVerificationService.Verify(verifyAst, verifyInterpreter, "test.old8");
        Assert.Empty(verification.Issues);
        compiledAction();
        Assert.Equal("0", ReadGlobal(interpreter, "a"));
    }

    /// <summary>
    /// 测试类声明和实例化的IL生成
    /// </summary>
    [Fact]
    public void ClassDeclaration_GenerateIl_ShouldGenerateCorrectIL()
    {
        // Arrange
        var code = @"
            class TestClass {
                value:int <- -1
                func init() -> void {
                    this.value <- 0
                }

                func get_value() -> int {
                    return this.value
                }
            }

            obj <- TestClass()
            result <- obj.get_value()
        ";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        // Act
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test.old8", interpreter);

        // Assert
        var verifyInterpreter = new LangInterpreter();
        var verifyAst = verifyInterpreter.Build(code);
        var verification = EcmaIlVerificationService.Verify(verifyAst, verifyInterpreter, "test.old8");
        Assert.Empty(verification.Issues);
        compiledAction();
        Assert.Equal("0", ReadGlobal(interpreter, "result"));
    }

    /// <summary>
    /// 测试lambda表达式的IL生成
    /// </summary>
    [Fact]
    public void LambdaExpression_GenerateIl_ShouldGenerateCorrectIL()
    {
        // Arrange
        var code = @"
            add <- (x:int, y:int) -> x + y
            result <- add(2, 3)
        ";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        // Act
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test.old8", interpreter);

        // Assert
        var verifyInterpreter = new LangInterpreter();
        var verifyAst = verifyInterpreter.Build(code);
        var verification = EcmaIlVerificationService.Verify(verifyAst, verifyInterpreter, "test.old8");
        Assert.Empty(verification.Issues);
        compiledAction();
        Assert.Equal("5", ReadGlobal(interpreter, "result"));
    }
}