using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 类型化 catch（<c>catch (ZeroDivisionError e)</c>）的三模式回归：
/// 语言错误按自身类型名与继承链匹配，非语言异常只命中通用 <c>Exception</c>。
/// </summary>
public class TypedCatchCrossModeTests
{
    private static string Capture(Action run)
    {
        var original = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            run();
            return string.Join(
                    "\n",
                    writer.ToString()
                        .Split('\n')
                        .Where(line => !line.StartsWith("[编译信息]", StringComparison.Ordinal)))
                .Trim();
        }
        finally
        {
            TestOutput.SetOut(original);
        }
    }

    private static (string Interpreter, string Il, string Vm) RunAllThreeModes(string code)
    {
        var interpreted = Capture(() =>
        {
            var interpreter = new LangInterpreter();
            interpreter.Build(code).Run(interpreter.Manager);
        });

        var compiled = Capture(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "test", interpreter)();
        });

        var virtualMachine = Capture(() =>
        {
            var vm = new Old8Lang.Bytecode.VM.VirtualMachine(
                new Old8Lang.Bytecode.BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
            vm.Execute();
        });

        return (interpreted, compiled, virtualMachine);
    }

    private static void AssertSameInAllModes(string code, string expected)
    {
        var (interpreted, compiled, virtualMachine) = RunAllThreeModes(code);
        Assert.Equal(expected, interpreted);
        Assert.Equal(interpreted, compiled);
        Assert.Equal(interpreted, virtualMachine);
    }

    [Fact]
    public void CatchByLanguageErrorName_WorksInAllModes()
    {
        const string code = """
            try {
                x <- 10 / 0
            } catch (ZeroDivisionError e) {
                PrintLine("typed:" + e.ErrorCode)
            }
            """;
        AssertSameInAllModes(code, "typed:ZERO_DIVISION_ERROR");
    }

    [Fact]
    public void CatchByBaseErrorName_MatchesInheritedType()
    {
        const string code = """
            try {
                x <- 10 / 0
            } catch (RuntimeError e) {
                PrintLine("base:" + e.ErrorCode)
            }
            """;
        AssertSameInAllModes(code, "base:ZERO_DIVISION_ERROR");
    }

    [Fact]
    public void TypedCatchOrdering_SkipsNonMatchingBlocksAndRethrowsToOuter()
    {
        const string code = """
            try {
                try {
                    x <- 10 / 0
                } catch (KeyError e) {
                    PrintLine("inner-wrong")
                }
            } catch (ZeroDivisionError e) {
                PrintLine("outer:" + e.ErrorCode)
            }
            """;
        AssertSameInAllModes(code, "outer:ZERO_DIVISION_ERROR");
    }

    [Fact]
    public void ClrTypeName_DoesNotMatchLanguageError()
    {
        const string code = """
            try {
                x <- 10 / 0
            } catch (DivideByZeroException e) {
                PrintLine("clr")
            } catch (Exception e) {
                PrintLine("fallback:" + e.ErrorCode)
            }
            """;
        AssertSameInAllModes(code, "fallback:ZERO_DIVISION_ERROR");
    }

    [Fact]
    public void ThrownNonErrorValue_OnlyMatchesGenericException()
    {
        const string code = """
            try {
                throw "boom"
            } catch (ZeroDivisionError e) {
                PrintLine("wrong")
            } catch (Exception e) {
                PrintLine("thrown:" + e)
            }
            """;
        AssertSameInAllModes(code, "thrown:boom");
    }
}
