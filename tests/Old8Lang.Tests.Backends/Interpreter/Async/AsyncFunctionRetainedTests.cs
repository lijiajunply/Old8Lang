using Old8Lang.Interpreter;
using Old8Lang.AST.Expression;
using Old8Lang.Error;

namespace Old8Lang.Tests.Interpreter.Async;

/// <summary>
/// 异步函数解释模式测试
/// </summary>
public class AsyncFunctionRetainedTests
{








    [Fact]
    public async Task AsyncFunction_WithException_ThrowsCorrectly()
    {
        // Arrange
        var code = """
                               async func failingFunction() -> int {
                                   await Task.Delay(10)
                                   throw "Async error occurred"
                                   return 42
                               }
                               task <- failingFunction()
                   """;
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // 等待异步任务完成
        await Task.Delay(100);

        // Assert - 获取任务并检查其状态
        var taskValue = interpreter.Manager.GetValue(new LangId("task")) as AST.Expression.Value.TaskLangValue;
        Assert.NotNull(taskValue);

        // 任务应该处于Failed状态
        Assert.Equal(AST.Expression.Value.TaskStatus.Failed, taskValue.Status);

        // 异常应该被捕获在任务中
        Assert.NotNull(taskValue.Exception);

        // 访问Result属性应该抛出异常
        Assert.ThrowsAny<Old8Exception>(() => taskValue.Await());
    }





}