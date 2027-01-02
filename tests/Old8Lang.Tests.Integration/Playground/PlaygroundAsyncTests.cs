using System.Text;
using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Playground;

[Collection("Sequential")]
public class PlaygroundAsyncTests
{
    private static async Task<(PlaygroundResult Result, string Output)> RunAsync(string source)
    {
        var output = new StringBuilder();
        var result = await new PlaygroundRunner().RunAsync(source, "", text => output.Append(text));
        return (result, output.ToString());
    }

    [Fact]
    public async Task AsyncAwaitAndDelay_RunWithoutThreads()
    {
        var (result, output) = await RunAsync("""
            async func compute(x:int):int {
                await Task.Delay(10)
                return x * 2
            }
            PrintLine(await compute(21))
            t <- Task.Delay(5)
            await t
            PrintLine("after-delay")
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("42\nafter-delay\n", output);
    }

    [Fact]
    public async Task TopLevelAwait_AndTaskCompletionSource_Work()
    {
        var (result, output) = await RunAsync("""
            tcs <- TaskCompletionSource()
            async func waiter():int {
                return await tcs.Task
            }
            pending <- waiter()
            await Task.Delay(5)
            tcs.SetResult(9)
            PrintLine((await pending).ToStr())
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("9\n", output);
    }

    [Fact]
    public async Task WhenAllAndWhenAny_Work()
    {
        var (result, output) = await RunAsync("""
            async func work(v:int, ms:int):int {
                await Task.Delay(ms)
                return v
            }
            results <- await Task.WhenAll([work(1, 10), work(2, 15)])
            PrintLine(results.Count().ToStr())
            PrintLine(results[0].ToStr() + "," + results[1].ToStr())
            first <- await Task.WhenAny([work(3, 20), work(4, 5)])
            PrintLine(first.ToStr())
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("2\n1,2\n4\n", output);
    }

    [Fact]
    public async Task AsyncErrors_PropagateToLanguageCatch()
    {
        var (result, output) = await RunAsync("""
            async func boom():int {
                await Task.Delay(5)
                throw ValueError("bad")
            }
            try {
                await boom()
                PrintLine("unexpected")
            } catch e {
                PrintLine(e.Type + ":" + e.Message)
            }
            PrintLine("done")
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("ValueError:bad\ndone\n", output);
    }

    [Fact]
    public async Task CaptureAsync_Works()
    {
        var (result, output) = await RunAsync("""
            async func ok():int {
                await Task.Delay(5)
                return 21
            }
            r <- await CaptureAsync(ok)
            PrintLine(r.IsSuccess().ToStr() + ":" + r.GetOrNull().ToStr())
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("true:21\n", output);
    }


    [Fact]
    public async Task AsyncFinally_AwaitRunsBeforeReturnAndAfterThrow()
    {
        var (result, output) = await RunAsync("""
            async func release(name) {
                await Task.Delay(5)
                PrintLine("release:" + name)
            }
            async func normal():int {
                try {
                    PrintLine("body")
                    await Task.Delay(1)
                    return 7
                } finally {
                    await release("normal")
                }
            }
            async func failing() {
                try {
                    await Task.Delay(1)
                    throw ValueError("bad")
                } finally {
                    await release("failing")
                }
            }
            PrintLine((await normal()).ToStr())
            try {
                await failing()
            } catch e {
                PrintLine("caught:" + e.Message)
            }
            PrintLine("done")
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("body\nrelease:normal\n7\nrelease:failing\ncaught:bad\ndone\n", output);
    }

    [Fact]
    public async Task AsyncLoopFinally_ContinueAndBreakAwaitCleanup()
    {
        var (result, output) = await RunAsync("""
            async func cleanup(tag) {
                await Task.Delay(1)
                PrintLine("cleanup:" + tag)
            }
            async func run() {
                for i <- 0, i < 4, i++ {
                    try {
                        PrintLine("loop:" + i.ToStr())
                        if i == 0 { continue }
                        if i == 2 { break }
                    } finally {
                        await cleanup(i.ToStr())
                    }
                    PrintLine("after:" + i.ToStr())
                }
            }
            await run()
            PrintLine("loop-done")
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("loop:0\ncleanup:0\nloop:1\ncleanup:1\nafter:1\nloop:2\ncleanup:2\nloop-done\n", output);
    }

    [Fact]
    public async Task FinallyThrowInsideAsyncFunction_IsCaughtByOuterCatch()
    {
        var (result, output) = await RunAsync("""
            async func f() {
                try {
                    try {
                        await Task.Delay(1)
                        throw ValueError("inner")
                    } finally {
                        await Task.Delay(1)
                        throw ValueError("finally")
                    }
                } catch e {
                    PrintLine("caught:" + e.Message)
                }
            }
            await f()
            PrintLine("done")
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("caught:finally\ndone\n", output);
    }

    [Fact]
    public async Task FinallyJumpInsideAsyncFunction_DoesNotOverridePendingReturn()
    {
        var (result, output) = await RunAsync("""
            async func breakFinally():int {
                try {
                    await Task.Delay(1)
                    return 1
                } finally {
                    for i in [1, 2] { break }
                }
            }
            async func continueFinally():int {
                i <- 0
                while i < 3 {
                    i <- i + 1
                    try {
                        await Task.Delay(1)
                        return 1
                    } finally {
                        continue
                    }
                }
                return 0
            }
            PrintLine((await breakFinally()).ToStr())
            PrintLine((await continueFinally()).ToStr())
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("1\n1\n", output);
    }

    [Fact]
    public async Task AsyncRecursion_IsGuardedWithoutHanging()
    {
        var (result, _) = await RunAsync("""
            async func boom(n) {
                await Task.Delay(1)
                return await boom(n + 1)
            }
            await boom(0)
            """).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(PlaygroundStatus.Failed, result.Status);
        Assert.True(result.RecursionLimitReached);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "RECURSION_ERROR");
    }

    [Theory]
    [InlineData("Task.WaitAll([Task.FromResult(1)])")]
    [InlineData("t <- Task.Delay(1)\nawait t\nx <- t.Result")]
    [InlineData("t <- Task.Delay(1)\nt.Wait()")]
    [InlineData("s <- [1, 2].AsAsync()")]
    [InlineData("async func g() {\n    yield 1\n}\ng()")]
    [InlineData("t <- Mutex()")]
    public async Task BlockingAndUnsupportedAsync_AreRejected(string source)
    {
        var (result, output) = await RunAsync(source);
        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Equal(string.Empty, output);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == PlaygroundErrorCodes.Unsupported);
    }
}
