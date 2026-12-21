using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Async;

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
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert - 验证编译成功
        Assert.NotNull(compiledAction);

        // 执行编译后的代码 - 验证执行不抛出异常
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);

        // Give task time to complete
        await Task.Delay(200);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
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

// 轮询等待取消生效，最多 5 秒，避免 CI 负载下定时器回调延迟
cancelled <- false
for waitStep in [1~100] {
    if token.IsCancellationRequested {
        cancelled <- true
        break
    }
    Thread.Sleep(50)
}";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert - 验证编译成功
        Assert.NotNull(compiledAction);

        // 执行编译后的代码 - 验证执行不抛出异常
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);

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
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert - 验证编译成功
        Assert.NotNull(compiledAction);

        // 执行编译后的代码 - 验证执行不抛出异常
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);

        // Give task time to complete
        await Task.Delay(300);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
    }

    #endregion
}

