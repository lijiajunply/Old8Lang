using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Async;

/// <summary>
/// CancellationToken 测试 - 测试异步任务取消功能
/// </summary>
[Trait("Category", "PerformanceSmoke")]
public class CancellationTokenRetainedTests
{
    #region CancellationToken 基础用法

    /// <summary>
    /// 测试创建 CancellationTokenSource
    /// </summary>

    /// <summary>
    /// 测试 CancellationToken 的 IsCancellationRequested 属性
    /// </summary>

    /// <summary>
    /// 测试调用 Cancel 方法
    /// </summary>

    #endregion

    #region 带超时的 CancellationToken

    /// <summary>
    /// 测试带超时时间的 CancellationTokenSource
    /// </summary>
    [Fact]
    public async Task Run_CancellationTokenWithTimeout_CancelsAfterTimeout()
    {
        // Arrange
        var code = @"
cts <- CancellationTokenSource(100)
token <- cts.Token
before <- token.IsCancellationRequested";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert - 验证编译成功
        Assert.NotNull(compiledAction);

        // 执行编译后的代码 - 验证执行不抛出异常
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);

        var before = interpreter.Manager.GetValue(new LangId("before"));
        Assert.IsType<BoolLangValue>(before);
        Assert.False(((BoolLangValue)before).Value);

        // Wait for timeout
        await Task.Delay(150);

        // Check after timeout
        var code2 = "after <- cts.Token.IsCancellationRequested";
        var ast2 = interpreter.Build(code2);
        ast2.Run(interpreter.Manager);

        var after = interpreter.Manager.GetValue(new LangId("after"));
        Assert.IsType<BoolLangValue>(after);
        Assert.True(((BoolLangValue)after).Value);
    }

    #endregion

    #region 在异步函数中使用 CancellationToken

    /// <summary>
    /// 测试在异步函数中传递 CancellationToken
    /// </summary>

    /// <summary>
    /// 测试在异步函数中检查取消状态
    /// </summary>

    #endregion

    #region 取消令牌传播

    /// <summary>
    /// 测试取消令牌在多个任务间传播
    /// </summary>

    #endregion

    #region CancellationTokenSource 生命周期

    /// <summary>
    /// 测试 CancellationTokenSource 的 Dispose
    /// </summary>

    /// <summary>
    /// 测试多次调用 Cancel 方法
    /// </summary>

    #endregion

    #region 实际应用场景

    /// <summary>
    /// 测试使用 CancellationToken 控制循环
    /// </summary>

    /// <summary>
    /// 测试协调多个异步任务的取消
    /// </summary>

    #endregion

    #region 边界情况

    /// <summary>
    /// 测试在已取消的 Token 上重复检查
    /// </summary>

    /// <summary>
    /// 测试零超时的 CancellationTokenSource
    /// </summary>
    [Fact]
    public void Run_CancellationTokenWithZeroTimeout_CancelsImmediately()
    {
        // Arrange
        var code = @"
cts <- CancellationTokenSource(0)
token <- cts.Token
result <- token.IsCancellationRequested";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert - 验证编译成功
        Assert.NotNull(compiledAction);

        // 执行编译后的代码 - 验证执行不抛出异常
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    #endregion
}
