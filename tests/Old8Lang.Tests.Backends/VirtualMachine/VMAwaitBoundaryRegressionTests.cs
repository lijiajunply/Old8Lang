using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Runtime;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine;

public class VMAwaitBoundaryRegressionTests
{
    private static VM AwaitValue(object value, bool uncancellable = false)
    {
        var file = CompileHelper.CompileToBytecode("result <- await \"injected\"");
        var main = file.Functions[file.EntryPointIndex];
        var load = Assert.Single(main.Instructions, i => i.OpCode == OpCode.LoadConst);
        load.Operand = file.ConstantPool.AddConstant(value);
        if (uncancellable)
            Assert.Single(main.Instructions, i => i.OpCode == OpCode.Await).OpCode = OpCode.AwaitUncancellable;
        return new VM(file);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LanguageTaskCancellation_RemainsActualCancellation(bool uncancellable)
    {
        var source = new TaskCompletionSource<LangValueType>();
        source.SetCanceled();
        var task = new TaskLangValue(source.Task, CancellationToken.None);
        var vm = AwaitValue(task, uncancellable);
        Assert.ThrowsAny<OperationCanceledException>(() => vm.Execute());
        Assert.Equal(System.Threading.Tasks.TaskStatus.Canceled, task.Task.Status);
    }

    [Fact]
    public void HostOwnCancellation_RemainsLanguageFault()
    {
        var task = HostTaskBridge.ConvertResult(Task.FromCanceled(new CancellationToken(true)), default);
        var vm = AwaitValue(task);
        var error = Assert.ThrowsAny<Old8Exception>(() => vm.Execute());
        Assert.Equal(Assert.IsAssignableFrom<Old8Exception>(HostTaskBridge.TranslateFault(new TaskCanceledException(), default)).ErrorCode, error.ErrorCode);
    }

    [Fact]
    public void HostFault_PreservesOriginalMessage()
    {
        var task = HostTaskBridge.ConvertResult(Task.FromException(new InvalidOperationException("host-fault")), default);
        var vm = AwaitValue(task);
        var error = Assert.ThrowsAny<Old8Exception>(() => vm.Execute());
        Assert.Contains("host-fault", error.FriendlyMessage);
    }

    [Fact]
    public void LanguageFault_PreservesExceptionIdentity()
    {
        var fault = new ArgumentError(default(Old8Lang.SourcePosition), "payload");
        var vm = AwaitValue(new TaskLangValue(Task.FromException<LangValueType>(fault)));
        Assert.Same(fault, Assert.Throws<ArgumentError>(() => vm.Execute()));
    }

    [Fact]
    public void PureWhenAllCancellation_KeepsOperationCancelledError()
    {
        var vm = new VM(CompileHelper.CompileToBytecode("""
            gate <- TaskCompletionSource()
            gate.SetCanceled()
            result <- ""
            try { await Task.WhenAll({gate.Task}) }
            catch e:OperationCancelledError { result <- e.ErrorCode }
            """));
        vm.Execute();
        Assert.Equal("OPERATION_CANCELLED_ERROR", vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void CompletedAwait_PreservesEagerStartupOrder()
    {
        var vm = new VM(CompileHelper.CompileToBytecode("""
            events <- ""
            async func run():int {
                events <- events + "a"
                value <- await Task.FromResult(7)
                events <- events + "b"
                return value
            }
            task <- run()
            events <- events + "c"
            result <- await task
            """));
        vm.Execute();
        Assert.Equal("abc", vm.GetGlobalVariable("events"));
        Assert.Equal(7, vm.GetGlobalVariable("result"));
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void StructuredReturn_CancelsAndJoinsSiblingCleanup()
    {
        var vm = new VM(CompileHelper.CompileToBytecode("""
            events <- ""
            async func sibling():int {
                try { await TaskCompletionSource().Task return 1 }
                finally { events <- events + "c" }
            }
            async func run():Result<int, string> {
                async scope {
                    child <- sibling()
                    value <- Result<int, string>.Err("bad")?
                    return Result<int, string>.Ok(value)
                }
                return Result<int, string>.Ok(0)
            }
            result <- (await run()).IsFailure()
            """));
        vm.Execute();
        Assert.Equal(true, vm.GetGlobalVariable("result"));
        Assert.Equal("c", vm.GetGlobalVariable("events"));
    }

    [Fact]
    public void AsyncRawPayload_IsPreservedAcrossAwait()
    {
        var vm = new VM(CompileHelper.CompileToBytecode("""
            async func fail():int { throw "raw-payload" }
            result <- ""
            try { await fail() } catch e { result <- e }
            """));
        vm.Execute();
        Assert.Equal("raw-payload", vm.GetGlobalVariable("result"));
    }


    [Fact]
    public void OrdinaryTaskFault_KeepsVmCustomErrorProjection()
    {
        var vm = new VM(CompileHelper.CompileToBytecode("""
            result <- ""
            try { await Task.FromException("ordinary-fault") }
            catch e { result <- "type:" + typeof(e) + ":" + e.ErrorCode + ":" + e.Message }
            """));
        vm.Execute();
        Assert.Equal("type:CustomError:RUNTIME_ERROR:ordinary-fault", Assert.IsType<StringLangValue>(vm.GetGlobalVariable("result")).Value);
    }

}
