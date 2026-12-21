using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Collections;

/// <summary>
/// Todo 863：字典 <c>Keys/Values</c> 与内建值方法的多余实参，
/// 解释器不再静默忽略；三种模式都拒绝（IL 在编译期、解释器/VM 在运行期）。
/// </summary>
public class ExtraArgumentRejectionCrossModeTests
{
    [Fact]
    public void DictionaryKeysAndValues_ExtraArguments_RejectedInAllModes()
    {
        const string code = """
            d <- {"a": 1, "b": 2}
            d.Keys(1)
            """;

        var interpreter = new LangInterpreter();
        Assert.ThrowsAny<Old8Exception>(() => interpreter.Build(code).Run(interpreter.Manager));

        var ilInterpreter = new LangInterpreter();
        Assert.ThrowsAny<Old8Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)());

        var vmInterpreter = new LangInterpreter();
        Assert.ThrowsAny<Old8Exception>(() =>
            new VM(new BytecodeCompiler().Compile(vmInterpreter.Build(code))).Execute());
    }

    [Fact]
    public void ZeroArgumentForms_StillWorkInAllModes()
    {
        const string code = """
            d <- {"a": 1, "b": 2}
            PrintLine(d.Keys().Count())
            PrintLine(d.Values().Count())
            i <- 42
            PrintLine(i.ToString())
            """;

        const string expected = "2\n2\n42\n";

        var interpreter = new LangInterpreter();
        Assert.Equal(expected, Capture(() => interpreter.Build(code).Run(interpreter.Manager)));

        var ilInterpreter = new LangInterpreter();
        Assert.Equal(expected, WithoutCompilerInfo(Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)())));

        var vmInterpreter = new LangInterpreter();
        Assert.Equal(expected, Capture(() =>
            new VM(new BytecodeCompiler().Compile(vmInterpreter.Build(code))).Execute()));
    }

    private static string Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string WithoutCompilerInfo(string stdout) =>
        string.Join('\n', stdout.Split('\n').Where(line =>
            !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));
}
