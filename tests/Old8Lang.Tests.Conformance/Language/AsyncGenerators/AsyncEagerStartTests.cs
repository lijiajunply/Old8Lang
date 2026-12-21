using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.AsyncGenerators;

/// <summary>
/// T09 回归：async 调用 eager 启动——同步段在调用返回前执行，
/// 首个未完成 await 才放行调用方；已完成任务的 await 不切换线程。
/// 用 TaskCompletionSource 作为受控挂起点，不依赖 Sleep。
/// </summary>
public class AsyncEagerStartTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "async_eager_start", ilInterp);
        ilAction();

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
    }

    private const string ControlledSuspensionCode = """
        counter <- 0
        tcs <- TaskCompletionSource()

        async func waitThenBump() -> int {
            counter <- counter + 1
            await tcs.Task
            counter <- counter + 1
            return counter
        }

        t <- waitThenBump()
        // 同步段已执行完，调用方在首个未完成 await 处被放行
        Assert.Equal(1, counter)

        tcs.TrySetResult(0)
        r <- await t
        Assert.Equal(2, counter)
        Assert.Equal(2, r)
        """;

    private const string CompletedAwaitStaysSynchronousCode = """
        counter <- 0

        async func inner() -> int {
            counter <- counter + 1
            return 1
        }

        async func outer() -> int {
            await inner()
            counter <- counter + 1
            return counter
        }

        t <- outer()
        // 被 await 的任务已完成时继续同步执行，整个同步段都在调用返回前完成
        Assert.Equal(2, counter)

        r <- await t
        Assert.Equal(2, r)
        """;

    [Fact]
    public void AsyncCall_EagerStart_SuspensionPoint_AcrossThreeModes()
    {
        RunAllThreeModes(ControlledSuspensionCode);
    }

    [Fact]
    public void AsyncCall_AwaitCompletedTask_StaysSynchronous_AcrossThreeModes()
    {
        RunAllThreeModes(CompletedAwaitStaysSynchronousCode);
    }
}
