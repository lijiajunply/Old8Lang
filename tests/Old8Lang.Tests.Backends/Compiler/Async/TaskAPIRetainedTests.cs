using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Async;

/// <summary>
/// IL 模式下的异步编程功能测试 - Task API
/// </summary>
public class TaskAPIRetainedTests
{
    [Fact]
    public void TaskDelay_CompilesAndExecutesCorrectly()
    {
        var code = @"
            import Time

            async func testDelay() {
                startTime <- Time.GetUnixTimeMilliseconds()
                await Task.Delay(100)
                endTime <- Time.GetUnixTimeMilliseconds()
                duration <- endTime - startTime

                Assert.True(duration >= 90)
            }

            await testDelay()
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = false;
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }



    [Fact]
    public void TaskWhenAny_CompilesAndExecutesCorrectly()
    {
        var code = @"
            async func fastTask() -> string {
                await Task.Delay(10)
                return ""fast""
            }
            
            async func slowTask() -> string {
                await Task.Delay(100)
                return ""slow""
            }
            
            async func testWhenAny() {
                tasks <- {fastTask(), slowTask()}
                result <- await Task.WhenAny(tasks)
                
                Assert.Equal(""fast"", result)
            }
            
            testWhenAny()
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = false;
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }



    [Fact]
    public void TaskWait_CompilesAndExecutesCorrectly()
    {
        var code = @"
            async func longRunning() -> string {
                await Task.Delay(100)
                return ""completed""
            }
            
            async func testWait() {
                task <- longRunning()
                task.Wait()
                result <- task.Result
                
                Assert.Equal(""completed"", result)
            }
            
            testWait()
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = false;
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }




    [Fact]
    public void TaskCancellation_CompilesAndExecutesCorrectly()
    {
        var code = @"
            async func longRunningTask(cts) -> string {
                i <- 0
                while i < 100 {
                    if cts.IsCancellationRequested {
                        throw ""Task cancelled""
                    }
                    await Task.Delay(10)
                    i <- i + 1
                }
                return ""completed""
            }
            
            async func testCancellation() {
                cts <- CancellationTokenSource()
                task <- longRunningTask(cts.Token)
                
                await Task.Delay(50)
                cts.Cancel()
                
                error <- """"
                try {
                    result <- await task
                } catch (e) {
                    error <- e
                }
                
                Assert.Equal(""Task cancelled"", error)
            }
            
            testCancellation()
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = false;
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

}
