
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// Todo 治理批次 9 的 IL 回归用例：void 返回的实例方法/全局函数结果被捕获、
/// 字符串 Assert.Equal、多参 Error 拼接。
/// </summary>
public class IlVoidReturnRegressionTests
{
    private static (string Out, string Err) CaptureOutputs(Action action)
    {
        var originalOut = TestOutput.Out;
        var originalError = TestOutput.Error;
        using var outWriter = new StringWriter();
        using var errorWriter = new StringWriter();
        TestOutput.SetOut(outWriter);
        TestOutput.SetError(errorWriter);

        try
        {
            action();
            return (outWriter.ToString(), errorWriter.ToString());
        }
        finally
        {
            TestOutput.SetOut(originalOut);
            TestOutput.SetError(originalError);
        }
    }

    private static (string Out, string Err) RunInterpreter(string code)
    {
        var (output, stderr, error) = MigratedConformanceBridge.RunOutcomeWithStderr(ExecutionMode.Interpreter, code);
        if (error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }

        return (output, stderr);
    }

    private static (string Out, string Err) RunIl(string code)
    {
        var (output, stderr, error) = MigratedConformanceBridge.RunOutcomeWithStderr(ExecutionMode.Il, code);
        if (error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }

        return (output, stderr);
    }

    private static (string Out, string Err) RunVm(string code)
    {
        var (output, stderr, error) = MigratedConformanceBridge.RunOutcomeWithStderr(ExecutionMode.Vm, code);
        if (error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }

        return (output, stderr);
    }

    [Fact]
    public void VoidInstanceMethodResult_CapturedIntoVariable_DoesNotProduceInvalidIl()
    {
        // 修复前：`r <- a.Insert(0, 9)` 的调用点不压语言值，结果被使用/打印时 IL001。
        const string code = """
            a <- {1, 2, 3}
            r <- a.Insert(0, 9)
            PrintLine("a=" + a.ToStr())
            PrintLine("hasR=" + (r is not null).ToStr())
            """;

        var interpreter = RunInterpreter(code);
        var il = RunIl(code);
        var vm = RunVm(code);

        Assert.Contains("a=[9, 1, 2, 3]", interpreter.Out);
        Assert.Contains("a=[9, 1, 2, 3]", il.Out);
        Assert.Contains("a=[9, 1, 2, 3]", vm.Out);
    }

    [Fact]
    public void VoidGlobalFunctionResult_CapturedIntoVariable_DoesNotProduceInvalidIl()
    {
        // 修复前：`r <- MutexLock(m)` 捕获 void 全局函数结果，IL001。
        const string code = """
            m <- MutexCreate()
            r <- MutexLock(m)
            MutexUnlock(m)
            PrintLine("done")
            """;

        var interpreter = RunInterpreter(code);
        var il = RunIl(code);
        var vm = RunVm(code);

        Assert.Contains("done", interpreter.Out);
        Assert.Contains("done", il.Out);
        Assert.Contains("done", vm.Out);
    }

    [Fact]
    public void StringAssertEqual_DoesNotStackOverflowInIl()
    {
        // 修复前：AssertHelper 解包「原地返回」的语言值后无限递归，-il 进程栈溢出。
        const string code = """
            Assert.Equal("a", "a")
            PrintLine("ok")
            """;

        var interpreter = RunInterpreter(code);
        var il = RunIl(code);
        var vm = RunVm(code);

        Assert.Contains("ok", interpreter.Out);
        Assert.Contains("ok", il.Out);
        Assert.Contains("ok", vm.Out);
    }

    [Fact]
    public void MultiArgumentError_ConcatenatesAllArguments()
    {
        // 修复前：IL 只输出第一个实参 "a"。
        const string code = """
            Error("a", "b", 3)
            """;

        var interpreter = RunInterpreter(code);
        var il = RunIl(code);
        var vm = RunVm(code);

        Assert.Contains("ab3", interpreter.Err);
        Assert.Contains("ab3", il.Err);
        Assert.Contains("ab3", vm.Err);
    }
}
