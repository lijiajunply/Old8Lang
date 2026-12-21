using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.VirtualMachine.Execution;

/// <summary>
/// 批次 50 项 1 回归：顶层全局变量「先读后赋值」不得在 VM 中退化成 <c>null</c>。
/// </summary>
/// <remarks>
/// 契约以解释器为准：赋值语句尚未执行时读取该全局名，运行期报
/// <c>NAME_ERROR</c>「名称 'x' 未定义」（IL 在编译期拒绝，属已登记的阶段差异）。
/// 显式 <c>x &lt;- null</c> 是合法空值，三模式都读回 <c>null</c>，不能被本修复误伤。
/// 缺陷背景：VM 构造时按 <c>BytecodeFile.GlobalVariables</c> 预建 null 槽位，
/// 把「从未赋值」伪装成合法 <c>null</c>；修复后槽位只在首次写入时创建。
/// </remarks>
public class VMUnassignedGlobalReadCrossModeTests
{
    private const string ReadBeforeAssignCode = """
        PrintLine(x)
        x <- 5
        """;

    private static string Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Replace("\r\n", "\n");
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "unassigned_global", interpreter)();
        });

        const string compileBanner = "[编译信息] 编译成功";
        var bannerIndex = output.IndexOf(compileBanner, StringComparison.Ordinal);
        return bannerIndex < 0
            ? output
            : output[(bannerIndex + compileBanner.Length)..].TrimStart('\n', '\r', ' ');
    }

    private static string RunVm(string code) => Capture(() =>
    {
        new VM(CompileHelper.CompileToBytecode(code)).Execute();
    });

    private static void AssertAllModes(string code, string expected)
    {
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void ReadBeforeAssign_ReportsSameNameErrorInInterpreterAndVm()
    {
        // 解释器契约：运行期 NAME_ERROR，位置指向读取点。
        var interpreterError = Assert.ThrowsAny<Old8Exception>(() =>
        {
            var interpreter = new LangInterpreter();
            interpreter.Build(ReadBeforeAssignCode).Run(interpreter.Manager);
        });

        var vmError = Assert.ThrowsAny<Old8Exception>(() =>
            new VM(CompileHelper.CompileToBytecode(ReadBeforeAssignCode)).Execute());

        Assert.Equal(NameError.ErrorCode, interpreterError.ErrorCode);
        Assert.Equal(interpreterError.ErrorCode, vmError.ErrorCode);
        Assert.Equal("名称 'x' 未定义", vmError.OriginalMessage);
        Assert.Equal(interpreterError.OriginalMessage, vmError.OriginalMessage);
        Assert.Equal(interpreterError.Position.Line, vmError.Position.Line);
        Assert.Equal(interpreterError.Position.Column, vmError.Position.Column);
        Assert.Equal(1, vmError.Position.Line);

        // IL 在编译期拒绝（已登记的阶段差异）。
        var ilError = Assert.ThrowsAny<System.Exception>(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(ReadBeforeAssignCode), "unassigned_global", interpreter)();
        });
        Assert.Contains("'x'", ilError.Message);
    }

    [Fact]
    public void ReadInsideFunctionBeforeAssign_ReportsNameErrorInAllThreeModes()
    {
        // 函数体按全局名读取尚未赋值的顶层变量：调用点必须报 NAME_ERROR，
        // 之后的 `x <- 5` 仍能正常建立绑定。
        const string code = """
            func readX() {
                return x
            }
            try {
                PrintLine(readX())
            } catch (e) {
                PrintLine(e.ErrorCode)
            }
            x <- 5
            PrintLine(x)
            """;

        AssertAllModes(code, "NAME_ERROR\n5\n");
    }

    [Fact]
    public void ExplicitNullGlobal_ReadsNullInAllThreeModes()
    {
        // 显式赋 null 是合法空值，不能被「未赋值即 NAME_ERROR」误伤。
        const string code = """
            x <- null
            PrintLine(x)
            PrintLine(TypeOf(x))
            """;

        AssertAllModes(code, "null\nNull\n");
    }

    [Fact]
    public void AssignedBeforeRead_KeepsValueInAllThreeModes()
    {
        const string code = """
            x <- 5
            PrintLine(x + 1)
            """;

        AssertAllModes(code, "6\n");
    }
}
