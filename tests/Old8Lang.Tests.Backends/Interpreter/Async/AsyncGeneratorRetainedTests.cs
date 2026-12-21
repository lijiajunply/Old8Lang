using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Backends.Interpreter.Async;

/// <summary>
/// 异步生成器测试
/// </summary>
public class AsyncGeneratorRetainedTests
{















    [Fact]
    public void AsyncGenerator_GeneratorWithTimeBasedLogic_HandlesTimeBasedGeneration()
    {
        // Arrange
        var code = @"
            import Time
            func timeBasedGenerator() {
                start <- Time.GetUnixTimeSeconds()
                for i in [1~3] {
                    elapsed <- Time.GetUnixTimeSeconds() - start
                    yield i + elapsed
                    await Task.Delay(10)
                }
            }
            count <- 0
            for value in timeBasedGenerator() {
                count <- count + 1
            }
            result <- count
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<IntLangValue>(result);
        Assert.Equal(3, ((IntLangValue)result).Value);
    }


    [Fact]
    public void AsyncGenerator_GeneratorWithPipeline_PipelinesGenerators()
    {
        // Arrange
        var code = @"
            func sourceGenerator()  {
                for i in [1~10] {
                    yield i
                }
            }
            func filterGenerator(source)  {
                for value in source {
                    if value % 2 == 0 {
                        yield value
                    }
                }
            }
            func transformGenerator(source)  {
                for value in source {
                    yield value * value
                }
            }
            sum <- 0
            filtered <- filterGenerator(sourceGenerator())
            transformed <- transformGenerator(filtered)
            for value in transformed {
                sum <- sum + value
            }
            result <- sum
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<IntLangValue>(result);
        Assert.Equal(220, ((IntLangValue)result).Value); // Even numbers 2,4,6,8,10 squared: 4+16+36+64+100 = 220
    }



}