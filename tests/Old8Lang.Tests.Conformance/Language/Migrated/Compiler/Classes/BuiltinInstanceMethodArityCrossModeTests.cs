using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 内置实例方法按语言声明形参数量绑定：多余实参在三种模式下都拒绝
/// （IL 编译期、解释器/VM 运行期），不再回落到 CLR 同名重载。
/// </summary>
public class BuiltinInstanceMethodArityCrossModeTests
{
    [Fact]
    public void IntToString_ExtraArgument_RejectedInAllModes()
    {
        const string code = """
            i <- 42
            i.ToString("X")
            """;

        AssertRejectedInAllModes(code);
    }

    [Fact]
    public void IntEquals_ExtraArgument_RejectedInAllModes()
    {
        const string code = """
            i <- 42
            i.Equals(42, 1)
            """;

        AssertRejectedInAllModes(code);
    }

    [Fact]
    public void ValidBuiltinCalls_StillWorkInAllModes()
    {
        const string code = """
            i <- 42
            PrintLine(i.ToString())
            s <- "hello world"
            PrintLine(s.Substring(0, 5))
            PrintLine(s.ToUpper())
            PrintLine(s.IndexOf("o"))
            PrintLine(s.Length())
            """;

        const string expected = "42\nhello\nHELLO WORLD\n4\n11\n";

        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    private static void AssertRejectedInAllModes(string code) => MigratedConformanceBridge.AssertAllModesThrow<Old8Exception>(code);

    private static string RunInterpreter(string code) => MigratedConformanceBridge.Interpreter(code);

    private static string RunIl(string code)
    {
        return MigratedConformanceBridge.Il(code);
    }

    private static string RunVm(string code) => MigratedConformanceBridge.Vm(code);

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
}
