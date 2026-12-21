namespace Old8Lang.Tests.Backends.Compiler.Unit;

/// <summary>
/// IL 验证开关按异步上下文隔离：一个测试/任务关掉验证，不能让并行的编译者跳过验证。
/// </summary>
[Collection("Sequential")]
public class IlVerificationIsolationTests
{
    [Fact]
    public async Task IlVerificationSwitch_IsIsolatedBetweenParallelAsyncContexts()
    {
        var previous = Old8Lang.Compiler.Compiler.IlVerificationEnabled;
        var childApplied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseChild = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var child = Task.Run(async () =>
        {
            Old8Lang.Compiler.Compiler.IlVerificationEnabled = false;
            childApplied.SetResult();
            await releaseChild.Task;
            return Old8Lang.Compiler.Compiler.IlVerificationEnabled;
        });

        try
        {
            await childApplied.Task;

            // 子上下文已关闭验证，父上下文仍是开启的（静态开关会在这里读到 false）。
            Assert.Equal(true, Old8Lang.Compiler.Compiler.IlVerificationEnabled);

            // 父上下文显式保持开启后再放行子上下文（静态开关会让子上下文读到 true）。
            Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;
            releaseChild.SetResult();

            Assert.Equal(false, await child);
            Assert.Equal(true, Old8Lang.Compiler.Compiler.IlVerificationEnabled);
        }
        finally
        {
            releaseChild.TrySetResult();
            await child;
            Old8Lang.Compiler.Compiler.IlVerificationEnabled = previous;
        }
    }
}
