using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Xunit;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// T32：数字分隔符在三种执行模式下的词法/字面量一致性。
/// </summary>
public class NumericSeparatorCrossModeTests
{
    private static string CaptureOutput(string code, string mode)
    {
        var writer = new StringWriter();
        var original = TestOutput.Out;
        TestOutput.SetOut(writer);
        try
        {
            switch (mode)
            {
                case "interpreter":
                {
                    var interpreter = new LangInterpreter();
                    interpreter.Build(code).Run(interpreter.Manager);
                    break;
                }
                case "il":
                {
                    var interpreter = new LangInterpreter();
                    Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "numeric_separator", interpreter)();
                    break;
                }
                default:
                {
                    var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
                    new VM(bytecode).Execute();
                    break;
                }
            }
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
    public void NumericSeparators_EvaluateSameAsPlainLiterals_AllModes()
    {
        const string code = """
            PrintLine("int:" + 999_999_999.ToStr() + ":" + 999999999.ToStr())
            PrintLine("neg:" + (-1_000).ToStr())
            PrintLine("fraction:" + 1_000.5_0.ToStr())
            PrintLine("exponent:" + 1_0e1_0.ToStr())
            """;

        const string expected = """
            int:999999999:999999999
            neg:-1000
            fraction:1000.5
            exponent:100000000000
            """;
        foreach (var mode in new[] { "interpreter", "il", "vm" })
        {
            Assert.Equal(expected, CaptureOutput(code, mode));
        }
    }

    [Theory]
    [InlineData("x <- 123_")]
    [InlineData("x <- 123__4")]
    [InlineData("x <- 1_.5")]
    [InlineData("x <- 1._5")]
    [InlineData("x <- 1e_5")]
    [InlineData("x <- 1e+_5")]
    public void InvalidNumericSeparator_IsRejectedBySyntaxCheck_AllModes(string code)
    {
        foreach (var mode in new[] { "interpreter", "il", "vm" })
        {
            var error = Assert.ThrowsAny<Old8Exception>(() => CaptureOutput(code, mode));
            Assert.Equal("SYNTAX_ERROR", error.ErrorCode);
            Assert.Contains("数字分隔符", error.Message);
        }
    }
}
