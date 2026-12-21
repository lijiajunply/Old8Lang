using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 变量重赋 null 的跨模式回归：IL 曾把首次赋 int 的变量槽位固定在 int，
/// 第二次赋 null（字面量或 object 返回值的函数调用）时按槽位收敛成 0，
/// 使 <c>y == null</c> 恒为 false、<c>typeof(y)</c> 报 Int，与解释器/虚拟机不一致。
/// </summary>
public class NullReassignmentCrossModeTests
{
    /// <summary>
    /// 进程内 IL 编译成功时会往 stdout 打印这行横幅；比较语言输出前先去掉。
    /// </summary>
    private const string IlCompileSucceededBanner = "[编译信息] 编译成功\n";

    private static Exception Unwrap(Exception exception)
    {
        while (exception is System.Reflection.TargetInvocationException { InnerException: not null } wrapper)
        {
            exception = wrapper.InnerException!;
        }

        return exception;
    }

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

    private static (string Out, string Err) RunInterpreter(string code) =>
        CaptureOutputs(() =>
        {
            var interpreter = new LangInterpreter();
            interpreter.Build(code, "null_reassign.old8").Run(interpreter.Manager);
        });

    private static (string Out, string Err) RunIl(string code)
    {
        var (output, error) = CaptureOutputs(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler
                .Compile(interpreter.Build(code, "null_reassign.old8"), "null_reassign.old8", interpreter)();
        });
        return (output.Replace(IlCompileSucceededBanner, ""), error);
    }

    private static (string Out, string Err) RunVm(string code) =>
        CaptureOutputs(() =>
        {
            var interpreter = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(interpreter.Build(code, "null_reassign.old8"));
            new VM(bytecode).Execute();
        });

    /// <summary>三模式执行同一段代码，返回比较后的语言输出（IL 已去掉编译横幅）。</summary>
    private static (string InterpreterOut, string IlOut, string VmOut) RunAllModes(string code)
    {
        var interpreter = RunInterpreter(code);
        var il = RunIl(code);
        var vm = RunVm(code);
        return (interpreter.Out, il.Out, vm.Out);
    }

    private static void AssertSameOutputAcrossModes(string code, params string[] expectedLines)
    {
        var (interpreterOut, ilOut, vmOut) = RunAllModes(code);

        Assert.Equal(interpreterOut, ilOut);
        Assert.Equal(interpreterOut, vmOut);

        var lines = interpreterOut
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .ToArray();
        Assert.Equal(expectedLines, lines);
    }

    private static Old8Exception AssertTypeErrorInAllModes(string code)
    {
        var interpreter = new LangInterpreter();
        var interpreterError = Unwrap(Assert.ThrowsAny<Exception>(() =>
            interpreter.Build(code, "null_reassign.old8").Run(interpreter.Manager)));

        var ilInterpreter = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(
            ilInterpreter.Build(code, "null_reassign.old8"), "null_reassign.old8", ilInterpreter);
        var ilError = Unwrap(Assert.ThrowsAny<Exception>(ilAction));

        var vmInterpreter = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(vmInterpreter.Build(code, "null_reassign.old8"));
        var vmError = Unwrap(Assert.ThrowsAny<Exception>(() => new VM(bytecode).Execute()));

        foreach (var error in new[] { interpreterError, ilError, vmError })
        {
            var old8Error = Assert.IsAssignableFrom<Old8Exception>(error);
            Assert.Equal(TypeError.ErrorCode, old8Error.ErrorCode);
            Assert.Contains("类型不匹配", old8Error.Message);
        }

        return (Old8Exception)interpreterError;
    }

    [Fact]
    public void ObjectFunctionNullReassignedToScalarVariable_ComparesNull_AllModes()
    {
        // 修复前：IL 把 y 固定在 int 槽位，getNull() 的 null 收敛成 0，判空输出 false。
        const string code = """
            func getNull() -> object { return null }

            y <- 5
            y <- getNull()
            PrintLine(y == null)
            """;

        AssertSameOutputAcrossModes(code, "true");
    }

    [Fact]
    public void NullLiteralReassignedToUnannotatedVariable_ComparesNull_AllModes()
    {
        // 未注解变量第二次赋 null 字面量：三模式都应按动态 null 处理。
        const string code = """
            y <- 5
            y <- null
            PrintLine(y == null)
            PrintLine(y == 5)
            """;

        AssertSameOutputAcrossModes(code, "true", "false");
    }

    [Fact]
    public void NullReassignment_MakesTypeofReportNull_AllModes()
    {
        // 修复前 IL 的 typeof(y) 是 Int（槽位仍是 int）。
        const string code = """
            func getNull() -> object { return null }

            y <- 5
            y <- getNull()
            PrintLine(typeof(y))
            y <- 7
            PrintLine(y + 1)
            """;

        AssertSameOutputAcrossModes(code, "Null", "8");
    }

    [Fact]
    public void BranchMergedScalarThenNullReassignment_AllModes()
    {
        // 分支汇合先定下 int 槽位，之后的直线赋值带入 null：
        // 修复前 IL 把 null 拆箱成 0（甚至抛 NULL_REFERENCE_ERROR）。
        const string code = """
            func getNull() -> object { return null }

            y <- 0
            if true { y <- 1 } else { y <- 2 }
            y <- getNull()
            PrintLine(y == null)

            z <- 0
            if false { z <- 1 } else { z <- 2 }
            z <- null
            PrintLine(z == null)
            """;

        AssertSameOutputAcrossModes(code, "true", "true");
    }

    [Fact]
    public void LoopBodyNullReassignment_ComparesNull_AllModes()
    {
        // 循环体里的重赋值由槽位预计算汇合为 object，三模式都应判空成功。
        const string code = """
            func getNull() -> object { return null }

            y <- 5
            for i <- 0, i < 2, i <- i + 1 {
                y <- getNull()
            }
            PrintLine(y == null)
            """;

        AssertSameOutputAcrossModes(code, "true");
    }

    [Fact]
    public void AnnotatedIntReassignedNull_ThrowsTypeError_AllModes()
    {
        // 非可空 int 注解仍然拒绝 null：三模式都报 TYPE_ERROR，不能因本次修复而被放宽。
        const string code = """
            x:int <- 123
            x <- null
            PrintLine(x == null)
            """;

        var interpreterError = AssertTypeErrorInAllModes(code);
        Assert.Contains("int", interpreterError.Message);
        Assert.Contains("null", interpreterError.Message);
    }

    [Fact]
    public void NullReassignedBackToScalar_KeepsWorking_AllModes()
    {
        // 拓宽成 object 槽位之后仍可写回标量并继续参与运算。
        const string code = """
            func getNull() -> object { return null }

            y <- 5
            y <- getNull()
            PrintLine(y == null)
            y <- 9
            PrintLine(y == null)
            PrintLine(y + 1)
            """;

        AssertSameOutputAcrossModes(code, "true", "false", "10");
    }
}
