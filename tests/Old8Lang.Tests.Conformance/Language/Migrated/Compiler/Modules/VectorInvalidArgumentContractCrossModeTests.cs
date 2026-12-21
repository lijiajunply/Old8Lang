using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// Vector 构造与静态工厂非法实参的跨模式契约（Todo 850）：
/// 半参构造（Vector2/3/4）、空参/非数值构造（VectorN）、静态工厂缺参与越界（VectorN.Unit）
/// 在解释、IL、VM 三种模式下都必须被语言 try/catch 捕获，且统一为 ARGUMENT_ERROR。
/// </summary>
public class VectorInvalidArgumentContractCrossModeTests
{
    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static string WithoutCompilerInfo(string stdout) =>
        string.Join('\n', stdout.Split('\n').Where(line =>
            !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));

    /// <summary>三种模式执行同一段代码，输出必须完全一致且等于 <paramref name="expected"/>。</summary>
    private static void AssertSameInAllModes(string code, string expected)
    {
        var interpreter = new LangInterpreter();
        Assert.Equal(expected, Capture(() => interpreter.Build(code).Run(interpreter.Manager)));

        var ilInterpreter = new LangInterpreter();
        var ilStdout = Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)());
        Assert.Equal(expected, WithoutCompilerInfo(ilStdout));

        var vmInterpreter = new LangInterpreter();
        Assert.Equal(expected, Capture(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(
                new BytecodeCompiler().Compile(vmInterpreter.Build(code))).Execute()));
    }

    private const string ArgumentCodes = "ARGUMENT_ERROR,ARGUMENT_ERROR,ARGUMENT_ERROR,ARGUMENT_ERROR," +
                                         "ARGUMENT_ERROR,ARGUMENT_ERROR,ARGUMENT_ERROR,ARGUMENT_ERROR,";

    private static string Body(string prefix) => $$"""
        caught <- 0
        codes <- ""
        try {
            {{prefix}}Vector2(1.0)
        } catch (e) {
            caught <- caught + 1
            codes <- codes + e.ErrorCode + ","
        }
        try {
            {{prefix}}Vector3(1.0)
        } catch (e) {
            caught <- caught + 1
            codes <- codes + e.ErrorCode + ","
        }
        try {
            {{prefix}}Vector4(1.0)
        } catch (e) {
            caught <- caught + 1
            codes <- codes + e.ErrorCode + ","
        }
        try {
            {{prefix}}VectorN()
        } catch (e) {
            caught <- caught + 1
            codes <- codes + e.ErrorCode + ","
        }
        try {
            {{prefix}}VectorN("x")
        } catch (e) {
            caught <- caught + 1
            codes <- codes + e.ErrorCode + ","
        }
        try {
            {{prefix}}VectorN.Unit()
        } catch (e) {
            caught <- caught + 1
            codes <- codes + e.ErrorCode + ","
        }
        try {
            {{prefix}}VectorN.Unit(3)
        } catch (e) {
            caught <- caught + 1
            codes <- codes + e.ErrorCode + ","
        }
        try {
            {{prefix}}VectorN.Unit(3, 9)
        } catch (e) {
            caught <- caught + 1
            codes <- codes + e.ErrorCode + ","
        }
        PrintLine("caught=" + caught.ToString())
        PrintLine("codes=" + codes)
        """;

    [Fact]
    public void SelectiveImport_InvalidArguments_AreCatchableArgumentErrors_AllModes()
    {
        AssertSameInAllModes(
            "import { Vector2, Vector3, Vector4, VectorN } from \"Vector\"\n" + Body(string.Empty),
            $"caught=8\ncodes={ArgumentCodes}\n");
    }

    [Fact]
    public void ModuleQualified_InvalidArguments_AreCatchableArgumentErrors_AllModes()
    {
        AssertSameInAllModes(
            "import \"Vector\"\n" + Body("Vector."),
            $"caught=8\ncodes={ArgumentCodes}\n");
    }

    [Theory]
    [InlineData("Vector2(1.0)")]
    [InlineData("Vector3(1.0)")]
    [InlineData("Vector4(1.0)")]
    [InlineData("VectorN()")]
    [InlineData("VectorN(\"x\")")]
    [InlineData("VectorN.Unit()")]
    [InlineData("VectorN.Unit(3)")]
    [InlineData("VectorN.Unit(3, 9)")]
    public void Interpreter_InvalidArguments_ThrowArgumentError(string call)
    {
        var interpreter = new LangInterpreter();
        var code = "import { Vector2, Vector3, Vector4, VectorN } from \"Vector\"\n" + call;

        var error = Assert.Throws<ArgumentError>(() =>
            interpreter.Build(code).Run(interpreter.Manager));

        Assert.Equal(ArgumentError.ErrorCode, ((Old8Exception)error).ErrorCode);
    }
}
