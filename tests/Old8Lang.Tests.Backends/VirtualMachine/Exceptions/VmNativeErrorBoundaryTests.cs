using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.VirtualMachine.Exceptions;

/// <summary>原生调用边界：错误类型、源码位置和引起错误的宿主异常。</summary>
public class VmNativeErrorBoundaryTests
{
    private static TException Run<TException>(string code) where TException : Exception
    {
        var interpreter = new LangInterpreter();
        var file = new BytecodeCompiler { Interpreter = interpreter }.Compile(interpreter.Build(code));
        return Assert.Throws<TException>(() => new Bytecode.VM.VirtualMachine(file).Execute());
    }

    [Theory]
    [InlineData("x <- 1\nGetClassInfo(5)", typeof(InvalidOperationException))]
    [InlineData("x <- 1\nCyclicBarrierCreate(0)", typeof(ArgumentOutOfRangeException))]
    public void HostFailure_KeepsCauseAndCallPosition(string code, Type cause)
    {
        var error = Run<InvalidOperationError>(code);

        Assert.IsType(cause, error.InnerException);
        Assert.Contains(error.InnerException!.Message, error.OriginalMessage);
        Assert.Equal(2, error.Position.Line);
    }

    [Fact]
    public void NativeLanguageValidationError_HasCallPosition()
    {
        var error = Run<InvalidOperationError>("x <- 1\nAtomicIntSet(\"a\", 1)");

        Assert.Contains("参数必须是整数", error.OriginalMessage);
        Assert.Equal(2, error.Position.Line);
    }

    [Theory]
    [InlineData("ParallelMap(1)")]
    [InlineData("ChannelTrySend(1)")]
    [InlineData("AtomicIntCreate(1, 2, 3)")]
    public void WrongArgumentCount_IsArgumentErrorAtCall(string call)
    {
        var error = Run<ArgumentError>("x <- 1\n" + call);

        Assert.Equal(2, error.Position.Line);
    }

    [Fact]
    public void StaticMethodInvalidArgument_IsArgumentErrorAtCall()
    {
        var error = Run<Old8Exception>("x <- 1\nTask.Delay(-5)");

        Assert.Equal("ARGUMENT_ERROR", error.ErrorCode);
        Assert.IsType<ArgumentOutOfRangeException>(error.InnerException);
        Assert.Equal(2, error.Position.Line);
    }

    [Fact]
    public void LanguageErrorFromNativeFunction_IsNotRewrapped()
    {
        var error = Run<TypeError>("ForEachAsync([], 5)");

        Assert.Null(error.InnerException);
    }
}
