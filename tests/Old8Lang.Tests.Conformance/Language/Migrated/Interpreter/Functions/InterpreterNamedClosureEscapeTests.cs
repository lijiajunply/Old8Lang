using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Functions;

/// <summary>
/// 解释器嵌套具名函数逃逸后保留外层捕获环境（批次 14）。
/// </summary>
/// <remarks>
/// 内层具名函数作为返回值逃逸后，经委托调用仍应读写外层函数局部变量，
/// 与 lambda 捕获以及 IL / 虚拟机行为一致。
/// </remarks>
public class InterpreterNamedClosureEscapeTests
{
    private static string Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Trim().Replace("\r\n", "\n");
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

    private static string RunVm(string code) => Capture(() =>
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    });

    private static string RunIl(string code)
    {
        var ilInterp = new LangInterpreter();
        var compiled = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp);
        return Capture(() => compiled());
    }

    [Fact]
    public void EscapedNamedFunction_WritesBackOuterLocal_InAllThreeModes()
    {
        const string code = """
            func makeCounter(seed: int) -> object {
                count <- seed
                func bump() -> int {
                    count <- count + 1
                    return count
                }
                return bump
            }

            f <- makeCounter(10)
            PrintLine(f().ToStr())
            PrintLine(f().ToStr())
            """;
        const string expected = "11\n12";

        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void EscapedNamedFunction_KeepsIndependentCapturePerOuterCall()
    {
        const string code = """
            func makeCounter(seed: int) -> object {
                count <- seed
                func bump() -> int {
                    count <- count + 1
                    return count
                }
                return bump
            }

            a <- makeCounter(0)
            b <- makeCounter(100)
            PrintLine(a().ToStr() + "," + a().ToStr() + "|" + b().ToStr())
            """;
        const string expected = "1,2|101";

        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void NonEscapingNestedCall_RemainsDirect()
    {
        const string code = """
            func direct(seed: int) -> int {
                count <- seed
                func bump() -> int {
                    count <- count + 1
                    return count
                }
                return bump() + bump()
            }

            PrintLine(direct(10).ToStr())
            """;
        const string expected = "23";

        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void EscapedFunctionReturningEscapedNestedFunction_MatchesVm()
    {
        const string code = """
            func outer() -> object {
                x <- 7
                func mid() -> object {
                    func inner() -> int {
                        x <- x + 1
                        return x
                    }
                    return inner
                }
                return mid()
            }

            g <- outer()
            PrintLine(g().ToStr() + "," + g().ToStr())
            """;
        const string expected = "8,9";

        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunVm(code));
    }
}
