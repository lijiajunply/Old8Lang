using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Concurrency;

/// <summary>
/// async scope 三模式受控并发契约：失败取消兄弟任务、提前退出清理、重复失败去重与等待全部子任务。
/// 使用 TaskCompletionSource 构造可控挂起点，不依赖固定休眠。
/// </summary>
public class AsyncScopeCrossModeTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Compiler.Compiler.Compile(ilInterp.Build(code), "async_scope_case", ilInterp);
        ilAction();

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
    }

    private const string FailureCancelsSiblingCode = """
        tcs <- TaskCompletionSource()
        cancelledSide <- 0
        async func waitForSignal():int {
            await tcs.Task
            cancelledSide <- cancelledSide + 1
            return 1
        }
        async func boom():int {
            throw "bad"
        }
        async func main():int {
            caught <- 0
            try {
                async scope {
                    a <- waitForSignal()
                    b <- boom()
                }
            } catch e:Exception {
                caught <- 1
            }
            return caught * 10 + cancelledSide
        }
        Assert.Equal(10, await main())
        """;

    private const string EarlyReturnCancelsAndWaitsCode = """
        async func waitForever():int {
            await TaskCompletionSource().Task
            return 1
        }
        async func main():int {
            async scope {
                a <- waitForever()
                return 5
            }
            return 0
        }
        Assert.Equal(5, await main())
        """;

    private const string BreakAndContinueCleanupCode = """
        async func waitForever():int {
            await TaskCompletionSource().Task
            return 1
        }
        async func main():int {
            i <- 0
            while i < 3 {
                i <- i + 1
                async scope {
                    a <- waitForever()
                    if i == 1 { continue }
                    if i == 2 { break }
                }
            }
            return i
        }
        Assert.Equal(2, await main())
        """;

    private const string DuplicateFailureIsDeduplicatedCode = """
        tcs <- TaskCompletionSource()
        async func failAfterGate():int {
            await tcs.Task
            throw "shared"
        }
        async func main():int {
            aggregate <- 0
            try {
                async scope {
                    f <- failAfterGate()
                    tcs.TrySetResult(0)
                    await f
                }
            } catch e:AggregateError {
                aggregate <- 1
            } catch e:Exception {
                aggregate <- 2
            }
            return aggregate
        }
        Assert.Equal(2, await main())
        """;

    private const string NormalScopeWaitScript = """
        gate <- TaskCompletionSource()
        gate2 <- TaskCompletionSource()
        c1 <- 0
        c2 <- 0
        async func child1():int {
            await gate.Task
            c1 <- 1
            return 1
        }
        async func child2():int {
            await gate.Task
            c2 <- 2
            return 2
        }
        async func outside():int {
            await gate2.Task
            return 9
        }
        async func main():int {
            ext <- outside()
            async scope {
                a <- child1()
                b <- child2()
                gate.TrySetResult(0)
            }
            if ext.IsCompleted { return 100 }
            gate2.TrySetResult(0)
            r <- await ext
            if r != 9 { return 101 }
            return c1 + c2
        }
        Assert.Equal(3, await main())
        """;

    [Fact]
    public void FailureRequestsCancellationAndWaitsSibling()
    {
        RunAllThreeModes(FailureCancelsSiblingCode);
    }

    [Fact]
    public void EarlyReturnCancelsSiblingAndPreservesReturnValue()
    {
        RunAllThreeModes(EarlyReturnCancelsAndWaitsCode);
    }

    [Fact]
    public void BreakAndContinueRequestCancellationAndCleanup()
    {
        RunAllThreeModes(BreakAndContinueCleanupCode);
    }

    [Fact]
    public void DuplicateFailureFromAwaitIsDeduplicated()
    {
        RunAllThreeModes(DuplicateFailureIsDeduplicatedCode);
    }

    [Fact]
    public void NormalCompletionWaitsAllChildrenAndIgnoresForeignTasks()
    {
        RunAllThreeModes(NormalScopeWaitScript);
    }

    [Fact]
    public void IndependentThrowsWithSameMessageAreAggregated() =>
        RunAllThreeModes("""
            async func fail():int { throw "same" }
            async func main():int {
                try {
                    async scope {
                        f <- fail()
                        try { await f } catch e:Exception { throw "same" }
                    }
                } catch e:AggregateError { return e.Count }
                  catch e:Exception { return 1 }
                return 0
            }
            Assert.Equal(2, await main())
            """);
}
