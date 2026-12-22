using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Interpreter.Exceptions;

/// <summary>
/// S5 成功分支：解释器的顺序、清理、早退、传播、确定赋值与生成器恢复。
/// </summary>
public class TryElseInterpreterTests
{
    private sealed record RunResult(string Output, Exception? Error);

    private static string Normalize(string text) => string.Join('\n', text
        .Replace("\r\n", "\n")
        .Replace('\r', '\n')
        .Split('\n')
        .Where(line => !line.StartsWith("[编译信息]", StringComparison.Ordinal)
                       && !line.StartsWith("[DEBUG]", StringComparison.Ordinal)))
        .Trim();

    private static RunResult Capture(Action action)
    {
        var original = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        Exception? error = null;
        try
        {
            action();
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            error = ex;
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return new RunResult(Normalize(writer.ToString()), error);
    }

    private static RunResult RunInterpreter(string code, string file = "try-else-s5-interpreter.old8")
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, file);
        return Capture(() => program.Run(interpreter.Manager));
    }

    [Fact]
    public void TryElse_S5_RunsElseThenFinallyOnceOnNormalCompletion()
    {
        const string code = """
            try {
                PrintLine("try")
            } catch (ValueError e) {
                PrintLine("catch")
            } else {
                PrintLine("else")
            } finally {
                PrintLine("finally")
            }
            """;

        var result = RunInterpreter(code);
        Assert.Null(result.Error);
        Assert.Equal("try\nelse\nfinally", result.Output);
    }

    [Fact]
    public void TryElse_S5_SkipsElseWhenCatchHandled()
    {
        const string code = """
            try {
                throw ValueError("x")
            } catch (ValueError e) {
                PrintLine("catch:" + e.Message)
            } else {
                PrintLine("wrong")
            } finally {
                PrintLine("finally")
            }
            """;

        var result = RunInterpreter(code);
        Assert.Null(result.Error);
        Assert.Equal("catch:x\nfinally", result.Output);
    }

    [Fact]
    public void TryElse_S5_SkipsElseAndRunsFinallyWhenUnmatchedErrorPropagates()
    {
        const string code = """
            try {
                try {
                    throw ValueError("x")
                } catch (KeyError e) {
                    PrintLine("wrong-catch")
                } else {
                    PrintLine("wrong-else")
                } finally {
                    PrintLine("inner-finally")
                }
            } catch (ValueError e) {
                PrintLine("outer:" + e.Message)
            }
            """;

        var result = RunInterpreter(code);
        Assert.Null(result.Error);
        Assert.Equal("inner-finally\nouter:x", result.Output);
    }

    [Fact]
    public void TryElse_S5_SkipsElseForReturnButRunsFinally()
    {
        const string code = """
            func f() {
                try {
                    return "r"
                } catch (ValueError e) {
                    PrintLine("wrong-catch")
                } else {
                    PrintLine("wrong-else")
                } finally {
                    PrintLine("finally")
                }
            }
            PrintLine(f())
            """;

        var result = RunInterpreter(code);
        Assert.Null(result.Error);
        Assert.Equal("finally\nr", result.Output);
    }

    [Fact]
    public void TryElse_S5_SkipsElseForBreakAndContinueThenCleansOnce()
    {
        const string code = """
            i <- 0
            while i < 3 {
                i <- i + 1
                try {
                    if i == 2 {
                        break
                    }
                    continue
                } catch (ValueError e) {
                    PrintLine("wrong-catch")
                } else {
                    PrintLine("wrong-else")
                } finally {
                    PrintLine("finally:" + i)
                }
            }
            PrintLine("done")
            """;

        var result = RunInterpreter(code);
        Assert.Null(result.Error);
        Assert.Equal("finally:1\nfinally:2\ndone", result.Output);
    }

    [Fact]
    public void TryElse_S5_ElseErrorBypassesSiblingCatchAndStillRunsFinally()
    {
        const string code = """
            try {
                try {
                    PrintLine("ok")
                } catch (ValueError e) {
                    PrintLine("wrong-catch")
                } else {
                    throw ValueError("from-else")
                } finally {
                    PrintLine("inner-finally")
                }
            } catch (ValueError e) {
                PrintLine("outer:" + e.Message)
            }
            """;

        var result = RunInterpreter(code);
        Assert.Null(result.Error);
        Assert.Equal("ok\ninner-finally\nouter:from-else", result.Output);
    }

    [Fact]
    public void TryElse_S5_AllowsReadWhenBothBranchesAssign()
    {
        const string code = """
            try {
                if true {
                    x <- 1
                } else {
                    x <- 2
                }
            } catch (ValueError e) {
                PrintLine("catch")
            } else {
                PrintLine(x)
            }
            """;

        var result = RunInterpreter(code);
        Assert.Null(result.Error);
        Assert.Equal("1", result.Output);
    }

    [Fact]
    public void TryElse_S5_AllowsReadWhenOtherBranchAlwaysThrows()
    {
        const string code = """
            try {
                if true {
                    x <- 1
                } else {
                    throw ValueError("no-fallthrough")
                }
            } catch (ValueError e) {
                PrintLine("catch")
            } else {
                PrintLine(x)
            }
            """;

        var result = RunInterpreter(code);
        Assert.Null(result.Error);
        Assert.Equal("1", result.Output);
    }

    [Fact]
    public void TryElse_S5_RejectsReadWhenOnlyOneBranchAssigns()
    {
        const string code = """
            try {
                if true {
                    x <- 1
                }
            } catch (ValueError e) {
                PrintLine("catch")
            } else {
                PrintLine(x)
            }
            """;

        var interpreter = new LangInterpreter();
        var error = Assert.Throws<SemanticError>(() => interpreter.Build(code, "try-else-s5-da.old8"));
        Assert.Equal(8, error.Position.Line);
        Assert.Equal("x", error.Position.TokenValue);
        Assert.Contains("未确定赋值", error.Message);
    }

    [Fact]
    public void TryElse_S5_RejectsReadWhenLoopMayRunZeroTimes()
    {
        const string code = """
            try {
                for i <- 0, i < 0, i <- i + 1 {
                    x <- 1
                }
            } catch (ValueError e) {
                PrintLine("catch")
            } else {
                PrintLine(x)
            }
            """;

        var interpreter = new LangInterpreter();
        var error = Assert.Throws<SemanticError>(() => interpreter.Build(code, "try-else-s5-loop.old8"));
        Assert.Equal(8, error.Position.Line);
        Assert.Equal("x", error.Position.TokenValue);
    }

    [Fact]
    public void TryElse_S5_KeepsOldRulesForExistingOuterVariable()
    {
        const string code = """
            x <- 0
            try {
                if false {
                    x <- 1
                }
            } catch (ValueError e) {
                PrintLine("catch")
            } else {
                PrintLine(x)
            }
            """;

        var result = RunInterpreter(code);
        Assert.Null(result.Error);
        Assert.Equal("0", result.Output);
    }

    [Fact]
    public void TryElse_S5_KeepsOldRulesForFunctionParameter()
    {
        const string code = """
            func f(x) {
                try {
                    if false {
                        x <- 1
                    }
                } catch (ValueError e) {
                    PrintLine("catch")
                } else {
                    PrintLine(x)
                }
            }
            f(5)
            """;

        var result = RunInterpreter(code);
        Assert.Null(result.Error);
        Assert.Equal("5", result.Output);
    }

    [Fact]
    public void TryElse_S5_GeneratorResumesElseWithoutRepeatingTry()
    {
        const string code = """
            func src() {
                try {
                    PrintLine("try")
                } catch (ValueError e) {
                    PrintLine("wrong-catch")
                } else {
                    PrintLine("else-1")
                    yield 1
                    PrintLine("else-2")
                    yield 2
                } finally {
                    PrintLine("finally")
                }
            }
            for v in src() {
                PrintLine("got:" + v)
            }
            """;

        var result = RunInterpreter(code);
        Assert.Null(result.Error);
        Assert.Equal("try\nelse-1\ngot:1\nelse-2\ngot:2\nfinally", result.Output);
    }
}