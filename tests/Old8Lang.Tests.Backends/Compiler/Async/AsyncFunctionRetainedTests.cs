using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Async;

/// <summary>
/// IL 模式下的异步编程功能测试 - 异步函数
/// </summary>
public class AsyncFunctionRetainedTests
{









    [Fact]
    public void AsyncFunctionWithDictionary_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            async func processDictionary(data:dict) -> dict {
                results <- {}
                
                // 假设字典有迭代方法
                keys <- {""key1"", ""key2"", ""key3""}
                i <- 0
                while i < keys.Count() {
                    key <- keys[i]
                    value <- data[key]
                    processed <- value * 10
                    await Task.Delay(30)
                    results[key] <- processed
                    i <- i + 1
                }
                
                return results
            }
            
            async func testDictionaryProcessing() {
                input <- {""key1"": 5, ""key2"": 10, ""key3"": 15}
                results <- await processDictionary(input)
                
                Assert.Equal(50, results[""key1""])
                Assert.Equal(100, results[""key2""])
                Assert.Equal(150, results[""key3""])
            }
            
            testDictionaryProcessing()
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