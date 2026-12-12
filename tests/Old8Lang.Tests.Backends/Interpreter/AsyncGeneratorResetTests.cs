using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Runtime;

/// <summary>
/// R2-7 回归：解释器异步生成器在 Reset/Dispose 时必须释放跨 yield 缓存的内部枚举器，
/// 取消并等待 ParallelMap 的在途回调，而不是让它们在后台继续执行。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Performance")]
public class AsyncGeneratorResetTests
{
    private const string Code = """
        started <- {}
        finished <- {}
        func slow(x) -> int {
            started.Add(x)
            if x == 2 {
                Sleep(200)
            }
            finished.Add(x)
            return x
        }
        async func produce() {
            async for item in ParallelMap([1, 2, 3, 4, 5], async (x) -> slow(x), 2, 2, true) {
                yield item
            }
        }
        g <- produce()
        """;

    [Fact]
    public void Reset_DisposesPendingInnerEnumerator_AndWaitsInFlightCallbacks()
    {
        var (interpreter, generator) = CreateAndAdvanceOneItem();
        WaitForConcurrentStart(interpreter);
        var startedBefore = Count(interpreter, "started");
        var finishedBefore = Count(interpreter, "finished");
        Assert.True(startedBefore >= 2, $"首个 yield 后应有在途回调，实际 started={startedBefore}");
        Assert.True(finishedBefore < startedBefore, "首个 yield 后应存在未完成的回调");

        generator.Reset();

        Assert.Equal(Count(interpreter, "started"), Count(interpreter, "finished"));
    }

    [Fact]
    public void Dispose_DisposesPendingInnerEnumerator_AndWaitsInFlightCallbacks()
    {
        var (interpreter, generator) = CreateAndAdvanceOneItem();

        generator.Dispose();

        Assert.Equal(Count(interpreter, "started"), Count(interpreter, "finished"));
    }

    private static (LangInterpreter Interpreter, AsyncGeneratorLangValue Generator) CreateAndAdvanceOneItem()
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(Code);
        ast.Run(interpreter.Manager);

        var generator = Assert.IsType<AsyncGeneratorLangValue>(
            interpreter.Manager.GetValue(new LangId("g")));

        generator.RunAsync(interpreter.Manager).Await();
        return (interpreter, generator);
    }

    private static int Count(LangInterpreter interpreter, string name) =>
        ((ListLangValue)interpreter.Manager.GetValue(new LangId(name))!).GetItems().Count();

    // 首个 yield 返回时 pump 可能尚未启动第二个回调，这里只等并发窗口就绪，再断言清理行为。
    private static void WaitForConcurrentStart(LangInterpreter interpreter)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        while (Count(interpreter, "started") < 2 && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(5);
        }
    }
}
