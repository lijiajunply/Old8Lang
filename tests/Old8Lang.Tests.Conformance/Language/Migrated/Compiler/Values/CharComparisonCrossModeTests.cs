using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Values;

/// <summary>
/// Char 的 &lt; / &gt; / &lt;= / &gt;= / == / != 在三种模式下按字符码比较，且与 CompareTo 结论一致。
/// 回归 VM 比较分派缺少 Char 分支、对两个 Char 报 INVALID_OPERATION_ERROR 的缺陷。
/// </summary>
public class CharComparisonCrossModeTests
{
    private const string Code = """
        a <- char(65)
        b <- char(66)
        PrintLine(a < b)
        PrintLine(a > b)
        PrintLine(a <= b)
        PrintLine(a >= b)
        PrintLine(a == b)
        PrintLine(a != b)
        PrintLine(b < a)
        PrintLine(b > a)
        PrintLine(b <= b)
        PrintLine(b >= b)
        PrintLine(a == a)
        PrintLine(a != a)
        PrintLine(a.CompareTo(b) < 0)
        PrintLine(b.CompareTo(a) > 0)
        PrintLine(a.CompareTo(a) == 0)

        c <- 'A'
        d <- 'B'
        PrintLine(c < d)
        PrintLine(d > c)
        PrintLine(d <= d)
        PrintLine(d >= d)
        PrintLine(c == d)
        PrintLine(c != d)
        PrintLine(c == a)
        opLess <- a < b
        cmpLess <- a.CompareTo(b) < 0
        PrintLine(opLess == cmpLess)
        """;

    private const string Expected = """
        true
        false
        true
        false
        false
        true
        false
        true
        true
        true
        true
        false
        true
        true
        true
        true
        true
        true
        true
        false
        true
        true
        true

        """;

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

    [Fact]
    public void CharComparisons_AndCompareTo_AreIdenticalAcrossAllModes()
    {
        var interp = new LangInterpreter();
        Assert.Equal(Expected, Capture(() => interp.Build(Code).Run(interp.Manager)));

        var ilInterp = new LangInterpreter();
        var ilStdout = Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(Code), "test", ilInterp)());
        var filtered = string.Join('\n', ilStdout.Split('\n').Where(line =>
            !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));
        Assert.Equal(Expected, filtered);

        var vmInterp = new LangInterpreter();
        Assert.Equal(Expected, Capture(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(new BytecodeCompiler().Compile(vmInterp.Build(Code))).Execute()));
    }
}
