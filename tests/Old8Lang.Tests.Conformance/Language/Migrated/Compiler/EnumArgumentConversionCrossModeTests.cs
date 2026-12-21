using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using Xunit;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// T36：枚举形参接收原始整数、as 安全转换与显式枚举构造的三模式结果登记。
/// </summary>
public class EnumArgumentConversionCrossModeTests
{
    private static void Execute(string code, string mode)
    {
        switch (mode)
        {
            case "interpreter":
            {
                var interpreter = new LangInterpreter();
                interpreter.Build(code).Run(interpreter.Manager);
                return;
            }
            case "il":
            {
                var interpreter = new LangInterpreter();
                Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "enum_argument", interpreter)();
                return;
            }
            default:
            {
                var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
                new VM(bytecode).Execute();
                return;
            }
        }
    }

    private static string CaptureOutput(string code, string mode)
    {
        var writer = new StringWriter();
        var original = TestOutput.Out;
        TestOutput.SetOut(writer);
        try
        {
            Execute(code, mode);
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        var output = writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
        return string.Join("\n", output.Split('\n')
            .Where(line => !line.StartsWith("[编译信息]", StringComparison.Ordinal)
                           && !line.StartsWith("[DEBUG]", StringComparison.Ordinal))).Trim();
    }

    [Fact]
    public void EnumArgumentAndConstruction_MatchAcrossModes()
    {
        const string code = """
            enum Color { Red <- 1, Green <- 2 }
            func Label(c: Color) -> string { return c.ToStr() }
            try {
                PrintLine("valid:" + Label(Color.Green))
            } catch (e) {
                PrintLine("valid-err:" + typeof(e).Name + ":" + e.ErrorCode)
            }
            try {
                PrintLine("intarg:" + Label(99))
            } catch (e) {
                PrintLine("intarg-err:" + typeof(e).Name + ":" + e.ErrorCode)
            }
            try {
                v <- 99 as Color
                PrintLine("as:" + (v == null).ToStr() + ":" + v.ToStr())
            } catch (e) {
                PrintLine("as-err:" + typeof(e).Name + ":" + e.ErrorCode)
            }
            try {
                w <- Color(99)
                PrintLine("ctor:" + w.ToStr())
            } catch (e) {
                PrintLine("ctor-err:" + typeof(e).Name + ":" + e.ErrorCode)
            }
            """;

        const string expected = """
            valid:2
            intarg-err:TypeError:TYPE_ERROR
            as:true:null
            ctor-err:InvalidOperationError:INVALID_OPERATION_ERROR
            """;
        foreach (var mode in new[] { "interpreter", "il", "vm" })
        {
            Assert.Equal(expected.TrimEnd('\n'), CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void EnumDiagnostics_AreLanguageErrorsWithMessageAndNoHostNullReference()
    {
        const string code = """
            enum Color { Red <- 1, Green <- 2 }
            func Label(c: Color) -> string { return c.ToStr() }
            try { Label(99) } catch (e) { PrintLine("intarg:" + e.Message) }
            try { x <- Color(99) } catch (e) { PrintLine("ctor:" + e.Message) }
            """;

        foreach (var mode in new[] { "interpreter", "il", "vm" })
        {
            var output = CaptureOutput(code, mode);
            Assert.Contains("intarg:类型不匹配: 期望 Color，但得到 int。参数 'c' 类型不匹配", output);
            Assert.Contains("ctor:对象 'Color' (类型: Value) 不可调用", output);
            Assert.DoesNotContain("NullReference", output);
            Assert.DoesNotContain("IL001", output);
        }
    }
}
