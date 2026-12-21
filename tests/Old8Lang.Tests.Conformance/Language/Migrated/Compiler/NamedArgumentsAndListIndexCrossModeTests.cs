using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 命名实参/默认值/params 与列表字符串下标赋值的跨模式契约。
/// </summary>
public class NamedArgumentsAndListIndexCrossModeTests
{
    private static string RunAllThreeModes(string code)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);

        try
        {
            var interpreter = new LangInterpreter();
            interpreter.Build(code).Run(interpreter.Manager);
            var expected = writer.ToString();
            writer.GetStringBuilder().Clear();

            var ilInterpreter = new LangInterpreter();
            var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "named_args", ilInterpreter);
            writer.GetStringBuilder().Clear();
            ilAction();
            var ilOutput = writer.ToString();
            writer.GetStringBuilder().Clear();

            var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
            new VM(bytecode).Execute();
            var vmOutput = writer.ToString();

            Assert.Equal(expected, ilOutput);
            Assert.Equal(expected, vmOutput);
            return expected;
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    [Fact]
    public void NamedArguments_DefaultsAndParams_ProduceIdenticalOutputInAllModes()
    {
        var output = RunAllThreeModes("""
            func h(a: 7, b: 8) -> int { return a * 100 + b }
            func g(params xs: array<int>) -> int { return Len(xs) }
            func m(a: 1, b: 2, c: 3) -> int { return a * 100 + b * 10 + c }
            PrintLine("h_b=" + h(b: 3).ToStr())
            PrintLine("h_1=" + h(1).ToStr())
            PrintLine("h_0=" + h().ToStr())
            PrintLine("g_0=" + g().ToStr())
            PrintLine("g_3=" + g(1, 2, 3).ToStr())
            PrintLine("m_c=" + m(c: 9).ToStr())
            PrintLine("m_ac=" + m(a: 4, c: 6).ToStr())
            """);
        Assert.Equal("h_b=703\nh_1=108\nh_0=708\ng_0=0\ng_3=3\nm_c=129\nm_ac=426\n", output);
    }

    [Fact]
    public void EmptyListStringKeyAssignment_IsCatchableTypeErrorWithIdenticalMessage()
    {
        var output = RunAllThreeModes("""
            x <- {}
            try {
                x["k"] <- 1
                PrintLine("no-error")
            } catch (e) {
                PrintLine("caught")
                PrintLine(e)
            }
            PrintLine("done")
            """);
        Assert.Equal("caught\n类型不匹配: 期望 IntValue，但得到 StringLangValue\ndone\n", output);
    }

    [Fact]
    public void DuplicateNamedArgument_RuntimeModesReportSameMessage()
    {
        const string code = """
            func f(a: 1, b: 2) -> int { return a + b }
            f(a: 1, a: 2, b: 3)
            """;

        var interpreter = new LangInterpreter();
        var interpreterError = Assert.ThrowsAny<Exception>(() =>
            interpreter.Build(code).Run(interpreter.Manager));

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        var vmError = Assert.ThrowsAny<Exception>(() => new VM(bytecode).Execute());

        Assert.IsType<ArgumentError>(interpreterError);
        // 错误消息带有时间戳与请求 ID，只比较语义部分。
        Assert.Contains("命名参数 'a' 重复指定", interpreterError.Message);
        Assert.Contains("命名参数 'a' 重复指定", vmError.Message);
    }
}
