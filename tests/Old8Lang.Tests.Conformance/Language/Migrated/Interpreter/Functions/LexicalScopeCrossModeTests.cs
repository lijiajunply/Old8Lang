using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Functions;

/// <summary>
/// 具名函数按词法作用域执行的跨模式测试。
/// 缺陷背景：解释模式执行顶层具名函数时直接沿用调用者的作用域，
/// <c>g</c> 的局部变量 <c>y</c> 会泄漏进 <c>f</c> 的函数体（动态作用域），
/// 与 IL（编译期未声明）和 VM（运行期 NAME_ERROR）不一致。
/// 修复后函数体只看到自身参数/局部、定义处可捕获的闭包变量与全局变量。
/// </summary>
public class LexicalScopeCrossModeTests
{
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

    private static string RunInterpreter(string code) => MigratedConformanceBridge.Interpreter(code);

    private static string RunIl(string code)
    {
        return MigratedConformanceBridge.Il(code);
    }

    private static string RunVm(string code) => MigratedConformanceBridge.Vm(code);

    private static void AssertAllModes(string code, string expected)
    {
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    private const string CallerLocalCode = """
        func f() {
            return y
        }
        func g() {
            y <- 5
            return f()
        }
        try {
            PrintLine(g())
        } catch (e) {
            PrintLine(e.ErrorCode)
        }
        """;

    [Fact]
    public void CallerLocal_InvisibleInInterpreter_ReportsNameError()
    {
        Assert.Equal("NAME_ERROR\n", RunInterpreter(CallerLocalCode));
    }

    [Fact]
    public void CallerLocal_InvisibleInVm_ReportsNameError()
    {
        Assert.Equal("NAME_ERROR\n", RunVm(CallerLocalCode));
    }

    [Fact]
    public void CallerLocal_IlRejectsAtCompileTime()
    {
        var error = MigratedConformanceBridge.AssertThrowsUnwrapped<CompilerException>(() => RunIl(CallerLocalCode));
        Assert.Contains("未声明", error.Message);
        Assert.Contains("y", error.Message);
    }

    [Fact]
    public void CallerLocal_UncaughtErrorIsLanguageNameError()
    {
        const string code = """
            func f() {
                return y
            }
            func g() {
                y <- 5
                return f()
            }
            PrintLine(g())
            """;

        var error = Assert.ThrowsAny<Old8Exception>(() => RunInterpreter(code));
        Assert.Equal("NAME_ERROR", error.ErrorCode);
        Assert.Contains("y", error.Message);
    }

    [Fact]
    public void GlobalVariable_StillVisibleInFunctionAcrossModes()
    {
        const string code = """
            g <- 9
            func f() {
                return g
            }
            PrintLine(f())
            """;

        AssertAllModes(code, "9\n");
    }

    [Fact]
    public void ClosureWriteBack_StillWorksAcrossModes()
    {
        const string code = """
            func outer() {
                x <- 1
                func inner() {
                    x <- x + 10
                    return x
                }
                inner()
                return x
            }
            PrintLine(outer())

            func makeAdder(n) {
                return (x) -> x + n
            }
            add5 <- makeAdder(5)
            PrintLine(add5(3))
            """;

        AssertAllModes(code, "11\n8\n");
    }

    private const string StaticMethodIsolationCode = """
        class S {
            public static func f() -> int {
                return z
            }
            public static func g() -> int {
                z <- 1
                return S.f()
            }
        }
        try {
            PrintLine(S.g())
        } catch (e) {
            PrintLine(e.ErrorCode)
        }
        """;

    [Fact]
    public void StaticMethod_DoesNotSeeCallerLocalInInterpreter()
    {
        Assert.Equal("NAME_ERROR\n", RunInterpreter(StaticMethodIsolationCode));
    }

    [Fact]
    public void StaticMethod_DoesNotSeeCallerLocalInVm()
    {
        Assert.Equal("NAME_ERROR\n", RunVm(StaticMethodIsolationCode));
    }

    [Fact]
    public void StaticMethod_IlRejectsCallerLocalAtCompileTime()
    {
        var error = MigratedConformanceBridge.AssertThrowsUnwrapped<CompilerException>(() => RunIl(StaticMethodIsolationCode));
        Assert.Contains("未声明", error.Message);
    }
}
