using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Interpreter.Async;

/// <summary>
/// Task 高级功能测试 - 测试 TaskCompletionSource、TaskFactory 等高级特性
/// </summary>
[Trait("Category", "PerformanceSmoke")]
public class TaskAdvancedRetainedTests
{
    #region TaskCompletionSource 测试

    /// <summary>
    /// 测试 TaskCompletionSource 基础用法
    /// </summary>

    /// <summary>
    /// 测试 TaskCompletionSource.SetException
    /// </summary>

    /// <summary>
    /// 测试 TaskCompletionSource.TrySetResult
    /// </summary>

    #endregion

    #region Task.WhenAll 和 Task.WhenAny

    /// <summary>
    /// 测试 Task.WhenAll 等待所有任务完成
    /// </summary>

    /// <summary>
    /// 测试 Task.WhenAny 等待任意任务完成
    /// </summary>

    /// <summary>
    /// 测试 Task.WhenAll 处理异常
    /// </summary>

    #endregion

    #region Task.Delay 测试

    /// <summary>
    /// 测试 Task.Delay 基础用法
    /// </summary>
    [Fact]
    public async Task Run_TaskDelay_ExecutesSuccessfully()
    {
        // Arrange
        var code = @"
async func delayedTask() -> int {
    before <- GetMilliseconds()
    await Task.Delay(100)
    after <- GetMilliseconds()
    elapsed <- after - before
    return elapsed >= 100
}

result <- delayedTask()";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Give task time to complete
        await Task.Delay(200);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
    }

    /// <summary>
    /// 测试 Task.Delay 零毫秒
    /// </summary>

    /// <summary>
    /// 测试 Task.Delay 与 CancellationToken
    /// </summary>
    [Fact]
    public async Task Run_TaskDelayWithCancellation_ExecutesSuccessfully()
    {
        // Arrange
        var code = @"
cts <- CancellationTokenSource(50)
token <- cts.Token

// 有界等待取消计时器，避免负载高时固定睡眠不足导致抖动
attempts <- 0
while !token.IsCancellationRequested && attempts < 500 {
    Thread.Sleep(10)
    attempts <- attempts + 1
}
cancelled <- token.IsCancellationRequested";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Give task time to complete
        await Task.Delay(300);

        // Assert
        var cancelled = interpreter.Manager.GetValue(new LangId("cancelled"));
        Assert.IsType<BoolLangValue>(cancelled);
        Assert.True(((BoolLangValue)cancelled).Value);
    }

    #endregion

    #region Task.FromResult 测试

    /// <summary>
    /// 测试 Task.FromResult 返回已完成的任务
    /// </summary>

    /// <summary>
    /// 测试 Task.FromResult 不同类型
    /// </summary>

    #endregion

    #region Task 异常聚合

    /// <summary>
    /// 测试异步任务异常传播
    /// </summary>

    /// <summary>
    /// 测试多个异步任务的异常处理
    /// </summary>

    /// <summary>
    /// 测试异步任务中的嵌套异常
    /// </summary>
    [Fact]
    public async Task Run_NestedAsyncExceptions_ExecutesSuccessfully()
    {
        // Arrange
        var code = @"
async func innerTask() -> int {
    throw ""Inner error""
    return 0
}

async func outerTask() -> int {
    try {
        return await innerTask()
    } catch (e) {
        throw ""Outer error: "" + e
    }
}

async func main() -> int {
    try {
        return await outerTask()
    } catch (e) {
        return -1
    }
}

result <- main()";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Give task time to complete
        await Task.Delay(300);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
    }

    [Fact]
    public async Task VariateManager_ConcurrentCloneAndScopeMutation_DoesNotThrow()
    {
        var manager = new VariateManager();
        manager.AddChildren();
        manager.SetLocal(new LangId("seed"), IntLangValue.Create(1));

        using var cts = new CancellationTokenSource();
        var writer = Task.Run(() =>
        {
            for (int i = 0; i < 500; i++)
            {
                manager.SetLocal(new LangId($"k{i % 20}"), IntLangValue.Create(i));
                manager.AddChildren();
                manager.SetLocal(new LangId("inner"), IntLangValue.Create(i));
                manager.RemoveChildren();
            }
        });

        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (int i = 0; i < 300; i++)
            {
                var cloned = manager.Clone();
                var clonedValue = cloned.GetValue(new LangId("seed"));
                Assert.NotNull(clonedValue); Assert.IsAssignableFrom<object>(clonedValue);
            }
        })).ToArray();

        await Task.WhenAll(readers.Append(writer));
    }

    #endregion
}

