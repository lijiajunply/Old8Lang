using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 字符串 for-in 的循环元素在三模式下都是语言 Char 值：
/// <c>TypeOf</c> 为 <c>Char</c>，字符比较、相等、<c>ToInt()</c>、大小写转换与字符串拼接结果一致。
/// </summary>
/// <remarks>
/// IL 模式曾把 <c>CharEnumerator</c> 产出的 char 改写成单字符 string，
/// 导致 <c>c &gt;= 'b'</c> 恒为 true、<c>c == 'a'</c> 恒为 false。现在循环元素保持原生 char
/// （语言 Char 值），动态来源也不再改写。
/// </remarks>
public class StringIterationCharSemanticsCrossModeTests
{
    [Fact]
    public void StringLoopVariable_HasCharSemanticsInAllModes()
    {
        const string code = """
            total <- 0
            for c in "abc" {
                PrintLine(TypeOf(c))
                PrintLine(c >= 'b')
                PrintLine(c == 'a')
                PrintLine(c.ToInt())
                PrintLine("x" + c)
                PrintLine(c.ToUpper())
                total <- total + c.ToInt()
            }
            PrintLine(total)
            """;

        var expected = Lines(
            "Char", "false", "true", "97", "xa", "A",
            "Char", "true", "false", "98", "xb", "B",
            "Char", "true", "false", "99", "xc", "C",
            "294");

        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void DynamicStringSource_LoopVariableKeepsCharSemanticsInAllModes()
    {
        const string code = """
            func dynText() -> object {
                return "hi"
            }
            sum <- 0
            for c in dynText() {
                PrintLine(TypeOf(c))
                PrintLine(c == 'h')
                PrintLine(c >= 'i')
                PrintLine(c.ToUpper())
                PrintLine("x" + c)
                sum <- sum + c.ToInt()
            }
            PrintLine(sum)
            """;

        var expected = Lines(
            "Char", "true", "false", "H", "xh",
            "Char", "false", "true", "I", "xi",
            "209");

        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void CharArrayIteration_StillYieldsCharsInAllModes()
    {
        const string code = """
            arr <- ['a', 'b']
            for c in arr {
                PrintLine(TypeOf(c))
                PrintLine(c == 'a')
                PrintLine(c >= 'b')
                PrintLine(c.ToInt())
                PrintLine(c.ToUpper())
            }
            """;

        var expected = Lines(
            "Char", "true", "false", "97", "A",
            "Char", "false", "true", "98", "B");

        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void StandaloneCharValues_KeepTheirSemanticsInAllModes()
    {
        const string code = """
            PrintLine(TypeOf('a'))
            PrintLine('b' >= 'a')
            PrintLine('a' == 'a')
            PrintLine('a'.ToInt())
            PrintLine('a'.ToUpper())
            x <- 'b'
            PrintLine(x.ToUpper())
            """;

        var expected = Lines("Char", "true", "true", "97", "A", "B");

        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    private static string Lines(params string[] lines) => string.Join("\n", lines) + "\n";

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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "charForIn", interpreter)();
        });

        const string compileBanner = "[编译信息] 编译成功";
        var bannerIndex = output.IndexOf(compileBanner, StringComparison.Ordinal);
        return bannerIndex < 0
            ? output
            : output[(bannerIndex + compileBanner.Length)..].TrimStart('\n', '\r', ' ');
    }

    private static string RunVm(string code) => Capture(() =>
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    });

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
