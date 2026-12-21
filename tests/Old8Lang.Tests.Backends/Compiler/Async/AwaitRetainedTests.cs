using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Async;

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
                
                // await Task.WhenAny 直接返回第一个完成任务的取值（与解释器/虚拟机一致）
                winner <- await Task.WhenAny(tasks)
                Assert.Equal(""fast"", winner)
                
                return winner
            }
            
            result <- await testTaskWhenAny()
            Assert.Equal(""fast"", result)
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
