using Old8Lang.Interpreter;
using Old8Lang.AST.Expression;
using Old8Lang.Error;

namespace Old8Lang.Tests.Backends.Interpreter.Async;

/// <summary>
/// 异步函数解释模式测试
/// </summary>
[Trait("Category", "PerformanceSmoke")]
public class AsyncFunctionRetainedTests
{








    [Fact]
    public async Task AsyncFunction_WithException_ThrowsCorrectly()
    {
        // Arrange
        var code = """
                               async func failingFunction():int {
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

        // Assert - 等待任务真正完成，避免固定延时在负载下提前断言
        var taskValue = interpreter.Manager.GetValue(new LangId("task")) as AST.Expression.Value.TaskLangValue;
        Assert.NotNull(taskValue);

        var completed = await Task.WhenAny(taskValue.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(taskValue.Task, completed);

        // 任务应该处于Failed状态
        Assert.Equal(AST.Expression.Value.TaskStatus.Failed, taskValue.Status);

        // 异常应该被捕获在任务中
        Assert.NotNull(taskValue.Exception);

        // 访问 Result 属性应原样抛出语言回调中的字符串值载体
        var thrown = Assert.Throws<Old8Lang.Runtime.IlSupport.LangThrownException>(() => taskValue.Await());
        Assert.Contains("Async error occurred", thrown.Message);
    }





}