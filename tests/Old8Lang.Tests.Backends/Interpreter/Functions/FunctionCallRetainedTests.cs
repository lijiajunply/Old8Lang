using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Backends.Interpreter.Functions;

/// <summary>
/// 函数调用解释模式测试
/// </summary>
public class FunctionCallRetainedTests(ITestOutputHelper testOutputHelper)
{










    [Fact]
    public void FunctionCall_WithTupleParameters_PassesTuplesCorrectly()
    {
        // Arrange
        var code = @"
            func getFirst(tuple:tuple) {
                if len(tuple) > 0 {
                    return tuple[0]
                } else {
                    return null
                }
            }
            numbers <- (10, 20)
            text <- (""hello"", ""world"")
            result1 <- getFirst(numbers)
            result2 <- getFirst(text)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result1 = interpreter.Manager.GetValue(new LangId("result1"));
        var result2 = interpreter.Manager.GetValue(new LangId("result2"));

        Assert.NotNull(result1);
        Assert.IsType<IntLangValue>(result1);
        Assert.Equal(10, ((IntLangValue)result1).Value);

        Assert.NotNull(result2);
        Assert.IsType<StringLangValue>(result2);
        Assert.Equal("hello", ((StringLangValue)result2).Value);
    }





    [Fact]
    public void FunctionCall_WithComplexLogic_HandlesComplexOperations()
    {
        // Arrange
        var code = @"
            func analyzeString(text:string) {
                letters <- 0
                digits <- 0
                others <- 0
                for char in text {
                    if (char >= 'a' and char <= 'z') or (char >= 'A' and char <= 'Z') {
                        letters <- letters + 1
                    } elif char >= '0' and char <= '9' {
                        digits <- digits + 1
                    } else {
                        others <- others + 1
                    }
                }
                return [letters, digits, others]
            }
            result <- analyzeString(""Hello123!@#"")
            lettersCount <- result[0]
            digitsCount <- result[1]
            othersCount <- result[2]
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        testOutputHelper.WriteLine($"Debug - Result: {result}");

        var lettersCount = interpreter.Manager.GetValue(new LangId("lettersCount"));
        var digitsCount = interpreter.Manager.GetValue(new LangId("digitsCount"));
        var othersCount = interpreter.Manager.GetValue(new LangId("othersCount"));

        testOutputHelper.WriteLine($"Debug - Letters: {lettersCount}, Digits: {digitsCount}, Others: {othersCount}");

        Assert.NotNull(lettersCount);
        Assert.IsType<IntLangValue>(lettersCount);
        Assert.Equal(5, ((IntLangValue)lettersCount).Value); // H e l l o

        Assert.NotNull(digitsCount);
        Assert.IsType<IntLangValue>(digitsCount);
        Assert.Equal(3, ((IntLangValue)digitsCount).Value); // 1 2 3

        Assert.NotNull(othersCount);
        Assert.IsType<IntLangValue>(othersCount);
        Assert.Equal(3, ((IntLangValue)othersCount).Value); // ! @ #
    }



    [Fact]
    public void FunctionCall_WithExpressionParameters_EvaluatesExpressions()
    {
        // Arrange
        var code = @"
            func calculate(a:int, b:int, operation:string) -> int {
                if operation == ""add"" {
                    return a + b
                } else if operation == ""multiply"" {
                    return a * b
                } else if operation == ""power"" {
                    return a ^ b
                } else {
                    return 0
                }
            }

            x <- 5
            y <- 3
            result1 <- calculate(x + 2, y * 2, ""add"")
            result2 <- calculate(x * y, x - y, ""multiply"")
            result3 <- calculate(2, 3, ""power"")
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
        Assert.IsType<IntLangValue>(result1);
        Assert.Equal(13, ((IntLangValue)result1).Value); // (5+2) + (3*2) = 7 + 6 = 13

        Assert.NotNull(result2);
        Assert.IsType<IntLangValue>(result2);
        Assert.Equal(30, ((IntLangValue)result2).Value); // (5*3) * (5-3) = 15 * 2 = 30

        Assert.NotNull(result3);
        Assert.IsType<IntLangValue>(result3);
        Assert.Equal(8, ((IntLangValue)result3).Value); // 2^3 = 8
    }

    [Fact]
    public void FunctionCall_WithComplexReturnTypes_HandlesVariousTypes()
    {
        // Arrange
        var code = @"
            func createComplexData() -> tuple {
                name <- ""Alice""
                age <- 25
                return (name, age)
            }

            result <- createComplexData()
            nameResult <- result[0]
            ageResult <- result[1]
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var nameResult = interpreter.Manager.GetValue(new LangId("nameResult"));
        var ageResult = interpreter.Manager.GetValue(new LangId("ageResult"));

        Assert.NotNull(nameResult);
        Assert.IsType<StringLangValue>(nameResult);
        Assert.Equal("Alice", ((StringLangValue)nameResult).Value);

        Assert.NotNull(ageResult);
        Assert.IsType<IntLangValue>(ageResult);
        Assert.Equal(25, ((IntLangValue)ageResult).Value);
    }
}