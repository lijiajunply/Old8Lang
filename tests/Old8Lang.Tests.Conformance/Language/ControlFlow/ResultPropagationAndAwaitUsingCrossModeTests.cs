using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

/// <summary>Result 后缀传播与 await using 的三模式语义与清理验收。</summary>
public class ResultPropagationAndAwaitUsingCrossModeTests
{
    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Trim();
    }

    private static (string Interpreter, string Il, string Vm) RunAllThreeModes(string code)
    {
        var interpreter = Capture(() =>
        {
            var interp = new LangInterpreter();
            interp.Build(code).Run(interp.Manager);
        });

        var il = Capture(() =>
        {
            var ilInterp = new LangInterpreter();
            Compiler.Compiler.Compile(ilInterp.Build(code), "result_await_using_case", ilInterp)();
        });

        var vm = Capture(() =>
        {
            var vmInterp = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new Bytecode.VM.VirtualMachine(bytecode).Execute();
        });

        return (interpreter, il, vm);
    }

    private static void AssertAllThreeModesOutput(string code, string expected = "ok")
    {
        var outputs = RunAllThreeModes(code);
        Assert.Equal(expected, outputs.Interpreter);
        Assert.Equal(expected, outputs.Il);
        Assert.Equal(expected, outputs.Vm);
    }

    private const string ResultPropagationSource = """
        cleanupCount <- 0
        func read(n:int):Result<int, string> {
            if n < 0 { return Result<int, string>.Err("neg") }
            return Result<int, string>.Ok(n * 2)
        }
        func test(n:int):Result<int, string> {
            v <- read(n)?
            return Result<int, string>.Ok(v + 1)
        }
        func convert(n:int):Result<string, string> {
            v <- read(n)?
            return Result<string, string>.Ok(v.ToStr())
        }
        func withCleanup(n:int):Result<int, string> {
            defer { cleanupCount <- cleanupCount + 1 }
            try {
                v <- read(n)?
                return Result<int, string>.Ok(v)
            } finally {
                cleanupCount <- cleanupCount + 1
            }
        }
        okResult <- test(3)
        errResult <- test(-1)
        converted <- convert(2)
        propagated <- withCleanup(-1)
        Assert.True(okResult.IsSuccess())
        Assert.Equal(7, okResult.GetOrNull())
        Assert.True(errResult.IsFailure())
        Assert.True(converted.IsSuccess())
        Assert.Equal("4", converted.GetOrNull())
        Assert.True(propagated.IsFailure())
        Assert.Equal(2, cleanupCount)
        PrintLine("ok")
        """;

    private const string AwaitUsingSource = """
        disposeOrder <- ""
        disposed <- 0
        async func okCleanup():int {
            return 1
        }
        class Resource {
            public name:string <- ""
            public failCleanup:bool <- false
            public func DisposeAsync():any {
                disposeOrder <- disposeOrder + this.name
                if this.failCleanup { throw ValueError("clean-" + this.name) }
                return okCleanup()
            }
        }
        func makeR(n:string, fail:bool):Resource {
            disposed <- disposed + 1
            r <- Resource()
            r.name <- n
            r.failCleanup <- fail
            return r
        }
        async func retOk():int {
            await using r <- makeR("r", false) {
                return 7
            }
            return 0
        }
        async func dual():int {
            await using d <- makeR("d", true) {
                throw ValueError("body")
            }
            return 0
        }
        async func nested():int {
            await using o <- makeR("o", false) {
                await using i <- makeR("i", false) {
                    throw ValueError("inner")
                }
            }
            return 0
        }
        async func main():int {
            Assert.Equal(7, await retOk())
            dualAggregated <- false
            try {
                await dual()
            } catch e:AggregateError {
                dualAggregated <- e.Count == 2 and e.Errors[0].Message == "body" and e.Errors[1].Message == "clean-d"
            }
            Assert.True(dualAggregated)
            nestedMessage <- ""
            try {
                await nested()
            } catch e:Exception {
                nestedMessage <- e.Message
            }
            Assert.Equal("inner", nestedMessage)
            return 1
        }
        Assert.Equal(1, await main())
        Assert.Equal("rdio", disposeOrder)
        Assert.Equal(4, disposed)
        PrintLine("ok")
        """;

    private const string ResultPropagationNullAndNoWriteSource = """
        observed <- 0
        func source(ok:bool):Result<any, string> {
            if ok { return Result<any, string>.Ok(null) }
            return Result<any, string>.Err("failed")
        }
        func unpack(ok:bool):Result<int?, string> {
            target <- 42
            target <- source(ok)?
            return Result<int?, string>.Ok(target)
        }
        func failKeep():Result<int, string> {
            target <- 42
            defer { observed <- target }
            target <- source(false)?
            return Result<int, string>.Ok(target)
        }
        okResult <- unpack(true)
        Assert.True(okResult.IsSuccess())
        Assert.True(okResult.GetOrNull() == null)
        failResult <- failKeep()
        Assert.True(failResult.IsFailure())
        Assert.Equal(42, observed)
        PrintLine("ok")
        """;

    private const string AwaitUsingCancellationSource = """
        gate <- TaskCompletionSource()
        started <- TaskCompletionSource()
        disposeFinished <- false
        async func releaseAsync():int {
            disposeFinished <- true
            return 1
        }
        class R {
            public func DisposeAsync():any {
                return releaseAsync()
            }
        }
        async func child():int {
            await using r <- R() {
                started.TrySetResult(0)
                await gate.Task
                return 1
            }
            return 0
        }
        async func parent():int {
            await started.Task
            throw ValueError("scope-fail")
        }
        async func main():int {
            caught <- false
            try {
                async scope {
                    c <- child()
                    p <- parent()
                }
            } catch e:AggregateError {
                caught <- e.Count == 2
            }
            Assert.True(caught)
            Assert.True(disposeFinished)
            return 1
        }
        Assert.Equal(1, await main())
        PrintLine("ok")
        """;

    private const string AwaitUsingCancellationAndCleanupFailureSource = """
        gate <- TaskCompletionSource()
        started <- TaskCompletionSource()
        cleanupRan <- false
        async func cleanupFail():int {
            cleanupRan <- true
            throw ValueError("cleanup-fail")
        }
        class R {
            public func DisposeAsync():any {
                return cleanupFail()
            }
        }
        async func child():int {
            await using r <- R() {
                started.TrySetResult(0)
                await gate.Task
                return 1
            }
            return 0
        }
        async func parent():int {
            await started.Task
            throw ValueError("parent-fail")
        }
        async func main():int {
            outerCount <- 0
            innerCount <- 0
            innerCode <- ""
            innerSecond <- ""
            try {
                async scope {
                    c <- child()
                    p <- parent()
                }
            } catch e:AggregateError {
                outerCount <- e.Count
                inner <- e.Errors[0]
                if typeof(inner).Name == "AggregateError" {
                    innerCount <- inner.Count
                    innerCode <- inner.Errors[0].ErrorCode
                    innerSecond <- inner.Errors[1].Message
                }
            }
            Assert.Equal(2, outerCount)
            Assert.Equal(2, innerCount)
            Assert.Equal("OPERATION_CANCELLED_ERROR", innerCode)
            Assert.Equal("cleanup-fail", innerSecond)
            Assert.True(cleanupRan)
            return 1
        }
        Assert.Equal(1, await main())
        PrintLine("ok")
        """;

    private const string AwaitUsingProtocolAndCleanupFailureSource = """
        async func noop():int {
            return 1
        }
        async func failCleanup():int {
            throw ValueError("cleanup-fail")
        }
        class SyncOnly {
            public func Dispose():any { return 1 }
        }
        class WrongArity {
            public func DisposeAsync(x:int):any { return noop() }
        }
        class StaticOnly {
            public static func DisposeAsync():any { return noop() }
        }
        class NonAwaitable {
            public func DisposeAsync():int { return 1 }
        }
        class CleanupFail {
            public func DisposeAsync():any { return failCleanup() }
        }
        async func returnsNormally():int {
            await using r <- CleanupFail() {
                return 7
            }
            return 0
        }
        async func main():int {
            rejected <- 0
            try { await using r <- null { PrintLine("unreachable") } } catch e:TypeError { rejected <- rejected + 1 }
            try { await using r <- SyncOnly() { PrintLine("unreachable") } } catch e:TypeError { rejected <- rejected + 1 }
            try { await using r <- WrongArity() { PrintLine("unreachable") } } catch e:TypeError { rejected <- rejected + 1 }
            try { await using r <- StaticOnly() { PrintLine("unreachable") } } catch e:TypeError { rejected <- rejected + 1 }
            Assert.Equal(4, rejected)
            bodyRan <- false
            try { await using r <- NonAwaitable() { bodyRan <- true } } catch e:TypeError { rejected <- rejected + 1 }
            Assert.Equal(5, rejected)
            Assert.False(bodyRan)
            cleanupMessage <- ""
            try {
                await returnsNormally()
            } catch e:ValueError {
                cleanupMessage <- e.Message
            }
            Assert.Equal("cleanup-fail", cleanupMessage)
            return 1
        }
        Assert.Equal(1, await main())
        PrintLine("ok")
        """;

    private static void AssertAllThreeModesThrowTypeError(string code)
    {
        var interp = new LangInterpreter();
        Assert.Throws<TypeError>(() => interp.Build(code).Run(interp.Manager));

        Assert.Throws<TypeError>(() =>
        {
            var ilInterp = new LangInterpreter();
            var ilAction = Compiler.Compiler.Compile(ilInterp.Build(code), "result_propagation_negative", ilInterp);
            ilAction();
        });

        Assert.Throws<TypeError>(() =>
        {
            var vmInterp = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new Bytecode.VM.VirtualMachine(bytecode).Execute();
        });
    }

    [Fact]
    public void ResultPropagation_ThreeModes()
    {
        AssertAllThreeModesOutput(ResultPropagationSource);
    }

    [Fact]
    public void ResultPropagation_OkNullAndErrorDoesNotWriteTarget()
    {
        AssertAllThreeModesOutput(ResultPropagationNullAndNoWriteSource);
    }

    [Fact]
    public void ResultPropagation_InvalidContextsAndTypesRejectedInAllModes()
    {
        string[] cases =
        [
            """
            func read():Result<int, string> { return Result<int, string>.Ok(1) }
            func bad():int { v <- read()?; return v }
            bad()
            """,
            """
            func bad() { v <- 1?; return 1 }
            bad()
            """,
            """
            func get():int { return 1 }
            func bad():Result<int, string> { v <- get()?; return Result<int, string>.Ok(v) }
            bad()
            """,
            """
            func read():Result<int, string> { return Result<int, string>.Ok(1) }
            func bad():Result<int, int> { v <- read()?; return Result<int, int>.Ok(v) }
            bad()
            """,
            """
            union Result<T, E> { Ok(v:T) Err(e:E) }
            func read():Result<int, string> { return Result<int, string>.Ok(1) }
            func bad():Result<int, string> { v <- read()?; return Result<int, string>.Ok(v) }
            bad()
            """,
            """
            target <- 1
            func read():Result<int, string> { return Result<int, string>.Ok(1) }
            func bad():Result<int, string> { target <- read()?; return Result<int, string>.Ok(target) }
            bad()
            """,
            """
            func read():Result<int, any> { return Result<int, any>.Err(123) }
            func bad():Result<int, string> { v <- read()?; return Result<int, string>.Ok(v) }
            bad()
            """
        ];

        foreach (var code in cases)
            AssertAllThreeModesThrowTypeError(code);
    }

    [Fact]
    public void AwaitUsing_ThreeModes()
    {
        AssertAllThreeModesOutput(AwaitUsingSource);
    }

    [Fact]
    public void AwaitUsing_CancellationStillWaitsCleanup()
    {
        AssertAllThreeModesOutput(AwaitUsingCancellationSource);
    }

    [Fact]
    public void AwaitUsing_CancellationAndCleanupFailureAggregateConsistently()
    {
        AssertAllThreeModesOutput(AwaitUsingCancellationAndCleanupFailureSource);
    }

    [Fact]
    public void AwaitUsing_ProtocolRejectedAndCleanupFailurePropagates()
    {
        AssertAllThreeModesOutput(AwaitUsingProtocolAndCleanupFailureSource);
    }
}
