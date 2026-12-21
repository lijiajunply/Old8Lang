using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Async;

/// <summary>
/// IL 模式下的异步编程功能测试 - 异步生成器
/// </summary>
public class AsyncGeneratorRetainedTests
{










    [Fact]
    public void AsyncGeneratorWithParallelProcessing_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            async func processDataItem(item:int) -> string {
                await Task.Delay(20)
                return ""processed_"" + item.ToStr()
            }
            
            async func processingGenerator(items:list) {
                i <- 0
                while i < items.Count() {
                    item <- items[i]
                    result <- await processDataItem(item)
                    await Task.Delay(5)
                    yield result
                    i <- i + 1
                }
            }
            
            async func consumeProcessingGenerator() {
                results <- {}
                async for processed in processingGenerator({1, 2, 3}) {
                    results.Add(processed)
                }
                
                expected <- {""processed_1"", ""processed_2"", ""processed_3""}
                Assert.Equal(expected, results)
            }
            
            await consumeProcessingGenerator()
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = false;

        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }
}