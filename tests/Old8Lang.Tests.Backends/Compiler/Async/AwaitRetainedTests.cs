using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Async;

/// <summary>
/// IL 模式下的异步编程功能测试 - Await 关键字
/// </summary>
public class AwaitRetainedTests
{














    [Fact]
    public void AwaitWithTaskWhenAny_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            async func fastTask() -> string {
                await Task.Delay(10)
                return ""fast""
            }
            
            async func slowTask() -> string {
                await Task.Delay(2000)
                return ""slow""
            }
            
            async func testTaskWhenAny() -> string {
                tasks <- {fastTask(), slowTask()}
                winnerTask <- await Task.WhenAny(tasks)
                winner <- await winnerTask
                
                // Task.WhenAny 返回第一个完成的任务结果
                Assert.Equal(""fast"", winner)
                
                return ""first completed""
            }
            
            result <- await testTaskWhenAny()
            Assert.Equal(""first completed"", result)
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
