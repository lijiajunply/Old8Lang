using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;

namespace Old8Lang.Tests.Backends.Compiler.Integration;

/// <summary>
/// IL 模式下流敏感类型窄化的集成测试（<c>x is T</c> 分支内按 T 读取）。
/// </summary>
[Collection("Sequential")]
public class FlowTypeNarrowingTests
{
    private static string CompileAndRun(string code)
    {
        var interpreter = new LangInterpreter();
        var originalConfig = TypeInferenceConfig.Instance.EnableTypeInference;
        var originalOut = TestOutput.Out;

        try
        {
            TypeInferenceConfig.Instance.EnableTypeInference = true;
            using var writer = new StringWriter();
            TestOutput.SetOut(writer);

            var ast = interpreter.Build(code);
            var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);
            compiledAction();

            return writer.ToString();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
            TypeInferenceConfig.Instance.EnableTypeInference = originalConfig;
        }
    }

    [Fact]
    public void IsCheck_NarrowsParameterInsideBranch()
    {
        var output = CompileAndRun(@"
            func f(value) -> int {
                if value is int {
                    x <- value + 1
                    return x
                } else {
                    return 0
                }
            }

            PrintLine(f(41))
            PrintLine(f(""s""))
        ");

        Assert.Contains("42", output);
        Assert.Contains("0", output);
    }

    [Fact]
    public void IsNotCheck_NarrowsElseBranch()
    {
        var output = CompileAndRun(@"
            func g(value) -> string {
                if value is not int {
                    return ""not int""
                }
                return ""int:"" + (value + 0).ToStr()
            }

            PrintLine(g(7))
            PrintLine(g(""x""))
        ");

        Assert.Contains("int:7", output);
        Assert.Contains("not int", output);
    }

    [Fact]
    public void Reassignment_InvalidatesNarrowing()
    {
        var output = CompileAndRun(@"
            func n(value) -> string {
                if value is int {
                    value <- ""changed""
                    return value
                }
                return ""no""
            }

            PrintLine(n(5))
        ");

        Assert.Contains("changed", output);
    }

    [Fact]
    public void BranchJoin_IntAndDouble_UsesDoubleSlot()
    {
        var output = CompileAndRun(@"
            func h(flag) -> double {
                x <- 0
                if flag {
                    x <- 1
                } else {
                    x <- 1.5
                }
                return x
            }

            PrintLine(h(true))
            PrintLine(h(false))
        ");

        Assert.Contains("1\n1.5", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void BranchJoin_ValueTypeToReference_DoesNotEmitInvalidIl()
    {
        var output = CompileAndRun(@"
            func f(flag) -> string {
                x <- 1
                if flag {
                    x <- ""a""
                } else {
                    x <- ""b""
                }
                return x
            }

            PrintLine(f(true))
            PrintLine(f(false))
        ");

        Assert.Contains("a", output);
        Assert.Contains("b", output);
    }

    [Fact]
    public void BranchJoin_ReferenceTypeToValueType_DoesNotEmitInvalidIl()
    {
        var output = CompileAndRun(@"
            func f(flag) -> int {
                x <- ""s""
                if flag {
                    x <- 1
                } else {
                    x <- 2
                }
                return x
            }

            PrintLine(f(true))
            PrintLine(f(false))
        ");

        Assert.Contains("1", output);
        Assert.Contains("2", output);
    }

    [Fact]
    public void BranchJoin_ThroughPath_KeepsOldValue()
    {
        var output = CompileAndRun(@"
            func f(flag) -> string {
                x <- ""old""
                if flag {
                    x <- ""new""
                }
                return x
            }

            PrintLine(f(true))
            PrintLine(f(false))
        ");

        Assert.Contains("new", output);
        Assert.Contains("old", output);
    }

    [Fact]
    public void BranchJoin_TopLevelGlobal_StaysGlobal()
    {
        var output = CompileAndRun(@"
            counter <- 0
            if true {
                counter <- 7
            } else {
                counter <- 9
            }

            func readCounter() -> int {
                return counter
            }

            PrintLine(readCounter())
        ");

        Assert.Contains("7", output);
    }

    [Fact]
    public void EarlyReturn_NarrowsContinuation()
    {
        var output = CompileAndRun(@"
            func f(value) -> int {
                if value is not int {
                    return -1
                }
                return value + 1
            }

            PrintLine(f(41))
            PrintLine(f(""x""))
        ");

        Assert.Contains("42", output);
        Assert.Contains("-1", output);
    }

    [Fact]
    public void BranchJoin_MixedThroughPath_KeepsOldValue()
    {
        var output = CompileAndRun(@"
            func f(flag) -> string {
                x <- 1
                if flag {
                    x <- ""s""
                }
                return x.ToStr()
            }

            PrintLine(f(true))
            PrintLine(f(false))
        ");

        Assert.Contains("s", output);
        Assert.Contains("1", output);
    }

    [Fact]
    public void Conjunction_NarrowsRightOperand()
    {
        var output = CompileAndRun(@"
            func f(value) -> int {
                if true && value is int {
                    return value + 1
                }
                return 0
            }

            PrintLine(f(41))
            PrintLine(f(""x""))
        ");

        Assert.Contains("42", output);
    }

    [Fact]
    public void IsString_NarrowsObjectToReferenceType()
    {
        var output = CompileAndRun(@"
            func f(value) -> string {
                if value is string {
                    return value + ""!""
                }
                return ""no""
            }

            PrintLine(f(""x""))
            PrintLine(f(1))
        ");

        Assert.Contains("x!", output);
        Assert.Contains("no", output);
    }
}
