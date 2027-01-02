using Old8Lang.Error;
using Old8Lang.Bytecode;
using Old8Lang.Error.Enhanced;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine;

public class VMOrdinaryLifecycleRegressionTests
{
    private static BytecodeFile Compile(string source, bool roundTrip)
    {
        var file = CompileHelper.CompileToBytecode(source);
        if (!roundTrip) return file;
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            file.WriteTo(writer);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        return BytecodeFile.ReadFrom(reader);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReturnRhs_IsEvaluatedOnceBeforeNestedFinallyAndLifoDefers(bool roundTrip)
    {
        var vm = new VM(Compile("""
            events <- ""
            calls <- 0
            func rhs():int { calls <- calls + 1 events <- events + "r" return 7 }
            func run():int {
                defer { events <- events + "a" }
                defer { events <- events + "b" }
                try {
                    try { return rhs() } finally { events <- events + "i" }
                } finally { events <- events + "o" }
            }
            result <- 10 + run()
            """, roundTrip));
        vm.Execute();
        Assert.Equal("rioba", vm.GetGlobalVariable("events"));
        Assert.Equal(1, vm.GetGlobalVariable("calls"));
        Assert.Equal(17, vm.GetGlobalVariable("result"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameFrameCatch_RetainsDeferUntilFallthrough(bool roundTrip)
    {
        var vm = new VM(Compile("""
            events <- ""
            func fail():int { throw "rhs" }
            func run():void {
                defer { events <- events + "d" }
                try { return fail() } catch e { events <- events + "c" }
                try { throw "inline" } catch e { events <- events + "h" }
                events <- events + "e"
            }
            run()
            """, roundTrip));
        vm.Execute();
        Assert.Equal("ched", vm.GetGlobalVariable("events"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FinallyReturn_OverridesPendingReturnWithoutStackLeak(bool roundTrip)
    {
        var vm = new VM(Compile("""
            events <- ""
            func run():int {
                defer { events <- events + "d" }
                try { return 1 } finally { events <- events + "f" return 2 }
            }
            result <- 10 + run() + run()
            """, roundTrip));
        vm.Execute();
        Assert.Equal("fdfd", vm.GetGlobalVariable("events"));
        Assert.Equal(14, vm.GetGlobalVariable("result"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rethrow_UnwindsFinallyBeforeDefer(bool roundTrip)
    {
        var vm = new VM(Compile("""
            events <- ""
            func run():void {
                defer { events <- events + "d" }
                try {
                    try { throw "body" } catch e { events <- events + "c" throw e }
                } finally { events <- events + "f" }
            }
            try { run() } catch e { events <- events + "x" }
            """, roundTrip));
        vm.Execute();
        Assert.Equal("cfdx", vm.GetGlobalVariable("events"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NamedDuplicate_PreservesLineThree(bool roundTrip)
    {
        var vm = new VM(Compile("""
            func label(name:string):string -> name
            name <- "Ada"
            label(name:, name: name)
            """, roundTrip));
        var error = Assert.Throws<ArgumentError>(() => vm.Execute());
        Assert.Equal("ARGUMENT_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Equal(3, error.Position.Line);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NamedValid_DefaultAndPositionalControls(bool roundTrip)
    {
        var vm = new VM(Compile("""
            func sum(a:int, b:int <- 2):int { return a + b }
            a <- 5
            first <- sum(a:)
            second <- sum(3, b: 4)
            third <- sum(b: 7, a: 1)
            """, roundTrip));
        vm.Execute();
        Assert.Equal(7, vm.GetGlobalVariable("first"));
        Assert.Equal(7, vm.GetGlobalVariable("second"));
        Assert.Equal(8, vm.GetGlobalVariable("third"));
    }

    [Theory]
    [InlineData("sum(a: 1, a: 2)")]
    [InlineData("sum(missing: 1)")]
    [InlineData("sum(1, a: 2)")]
    [InlineData("sum(b: 2)")]
    public void NamedInvalid_UsesCallPosition(string call)
    {
        var vm = new VM(Compile("func sum(a:int, b:int):int { return a + b }\n// call follows\n" + call, true));
        var error = Assert.Throws<ArgumentError>(() => vm.Execute());
        Assert.Equal("ARGUMENT_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Equal(3, error.Position.Line);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AwaitUsing_ManualAndPropagationUnwindBeforeDefer(bool propagate)
    {
        var body = propagate
            ? "value <-? Result<int, string>.Err(\"bad\")"
            : "result <- Result<int, string>.Err(\"bad\") if result.IsFailure() { return result }";
        var vm = new VM(Compile("""
            events <- ""
            async func completed():int { return 0 }
            class Resource {
                public func DisposeAsync():any { events <- events + "u" return completed() }
            }
            """ + "\nasync func run():Result<int, string> { defer { events <- events + \"d\" } await using r <- Resource() { try { " + body + "\n return Result<int, string>.Ok(1) } finally { events <- events + \"f\" } } }\nresult <- (await run()).IsFailure()", true));
        vm.Execute();
        Assert.Equal("fud", vm.GetGlobalVariable("events"));
        Assert.Equal(true, vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void DeferFailure_IsIsolatedAndRemainingActionsRunOnce()
    {
        var vm = new VM(Compile("""
            events <- ""
            func run():int {
                defer { events <- events + "a" }
                defer { events <- events + "b" throw "defer-fault" }
                defer { events <- events + "c" }
                try { return 3 } finally { events <- events + "f" }
            }
            result <- 10 + run()
            """, false));
        vm.Execute();
        Assert.Equal("fcba", vm.GetGlobalVariable("events"));
        Assert.Equal(13, vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void AwaitUsing_DoubleFaultAggregatesBeforeFunctionDefer()
    {
        var vm = new VM(Compile("""
            events <- ""
            disposals <- 0
            class Resource {
                public func DisposeAsync():any {
                    disposals <- disposals + 1
                    events <- events + "u"
                    throw ValueError("dispose")
                }
            }
            async func run():int {
                defer { events <- events + "d" }
                await using item <- Resource() {
                    try { throw ValueError("body") }
                    finally { events <- events + "f" }
                }
                return 0
            }
            message <- ""
            try { await run() }
            catch e:AggregateError { message <- e.Errors[0].Message + ":" + e.Errors[1].Message }
            """, true));
        vm.Execute();
        Assert.Equal("body:dispose", vm.GetGlobalVariable("message"));
        Assert.Equal("fud", vm.GetGlobalVariable("events"));
        Assert.Equal(1, vm.GetGlobalVariable("disposals"));
    }


    [Fact]
    public void DisposeReturnValue_DoesNotReplacePendingReturnOrCallerOperand()
    {
        var vm = new VM(Compile("""
            events <- ""
            disposals <- 0
            class Resource {
                public func dispose():int {
                    disposals <- disposals + 1
                    events <- events + "u"
                    return 999
                }
            }
            func run():int {
                defer { events <- events + "d" }
                using item <- Resource() {
                    try { return 7 } finally { events <- events + "f" }
                }
                return 0
            }
            result <- 10 + run()
            """, true));
        vm.Execute();
        Assert.Equal(17, vm.GetGlobalVariable("result"));
        Assert.Equal("fud", vm.GetGlobalVariable("events"));
        Assert.Equal(1, vm.GetGlobalVariable("disposals"));
    }

}
