using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 定长解构 <c>[a, b, c] &lt;- [1, 2]</c> / <c>(a, b, c) &lt;- (1, 2)</c> 的跨模式回归：
/// 元素不足时必须抛可捕获的语言错误，并且在写任何目标之前完成校验（原子失败）。
/// 同时锁定 const 目标不落值、以及多出的元素仍被忽略这两条既有契约。
/// </summary>
public class FixedDestructuringAtomicityTests
{
    private static string Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Trim().Replace("\r\n", "\n");
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunInterpreter(string code) => Capture(() =>
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
    });

    private static string RunIl(string code)
    {
        var output = Capture(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "fixed_destructuring", interpreter)();
        });

        // IL 编译成功时会先打印一行横幅，跨模式比较 stdout 时去掉它。
        const string compileBanner = "[编译信息] 编译成功";
        return output.StartsWith(compileBanner, StringComparison.Ordinal)
            ? output[compileBanner.Length..].TrimStart('\n')
            : output;
    }

    private static string RunVm(string code) => Capture(() =>
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    });

    private static void AssertAllModesOutput(string expected, string code)
    {
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    private static void AssertAllModesThrowInvalidOperation(string code)
    {
        var interpreter = new LangInterpreter();
        var interpreterError = Assert.ThrowsAny<Old8Exception>(() =>
            interpreter.Build(code).Run(interpreter.Manager));
        Assert.Equal("INVALID_OPERATION_ERROR", interpreterError.ErrorCode);

        var ilInterpreter = new LangInterpreter();
        var ilError = Assert.ThrowsAny<Old8Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "fixed_destructuring", ilInterpreter)());
        Assert.Equal("INVALID_OPERATION_ERROR", ilError.ErrorCode);

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        var vmError = Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode).Execute());
        Assert.Equal("INVALID_OPERATION_ERROR", vmError.ErrorCode);
    }

    [Fact]
    public void ArrayDestructuring_ShortSource_ThrowsInvalidOperationInAllModes()
    {
        AssertAllModesThrowInvalidOperation("""
            a <- 0
            b <- 0
            c <- 0
            if true {
                [a, b, c] <- [1, 2]
            }
            """);
    }

    [Fact]
    public void ArrayDestructuring_ShortSource_LeavesEveryTargetUnchanged()
    {
        AssertAllModesOutput("1|0|0|0", """
            a <- 0
            b <- 0
            c <- 0
            caught <- 0
            try { [a, b, c] <- [1, 2] } catch (e) { caught <- 1 }
            PrintLine(caught.ToStr() + "|" + a.ToStr() + "|" + b.ToStr() + "|" + c.ToStr())
            """);
    }

    [Fact]
    public void ArrayDestructuring_ExtraElements_StillIgnored()
    {
        AssertAllModesOutput("1|2", """
            [a, b] <- [1, 2, 3]
            PrintLine(a.ToStr() + "|" + b.ToStr())
            """);
    }

    [Fact]
    public void ArrayDestructuring_ConstTarget_RejectedWithoutOverwriting()
    {
        AssertAllModesOutput("1|1", """
            ro : const <- 1
            caught <- 0
            try { [ro, x] <- [2, 3] } catch (e) { caught <- 1 }
            PrintLine(caught.ToStr() + "|" + ro.ToStr())
            """);
    }

    [Fact]
    public void TupleDestructuring_ShortTuple_LeavesEveryTargetUnchanged()
    {
        AssertAllModesOutput("1|0|0|0", """
            a <- 0
            b <- 0
            c <- 0
            caught <- 0
            try { (a, b, c) <- (1, 2) } catch (e) { caught <- 1 }
            PrintLine(caught.ToStr() + "|" + a.ToStr() + "|" + b.ToStr() + "|" + c.ToStr())
            """);
    }

    [Fact]
    public void TupleDestructuring_ShortListSource_LeavesEveryTargetUnchanged()
    {
        AssertAllModesOutput("1|0|0|0", """
            a <- 0
            b <- 0
            c <- 0
            caught <- 0
            try { (a, b, c) <- [1, 2] } catch (e) { caught <- 1 }
            PrintLine(caught.ToStr() + "|" + a.ToStr() + "|" + b.ToStr() + "|" + c.ToStr())
            """);
    }

    [Fact]
    public void TupleDestructuring_ShortTuple_ThrowsInvalidOperationInAllModes()
    {
        AssertAllModesThrowInvalidOperation("""
            a <- 0
            b <- 0
            c <- 0
            (a, b, c) <- (1, 2)
            """);
    }
}
