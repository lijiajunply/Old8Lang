using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Closures;

/// <summary>
/// 闭包捕获与 <c>is</c> 类型窄化交互的跨模式回归。
/// 缺陷背景：窄化分支读取被闭包捕获的变量时，IL 只按捕获槽位的静态类型（object）
/// 加载，没有按窄化类型补拆箱，对象引用被当成原生值参与算术，得到垃圾值；
/// 解释器与虚拟机正常输出。
/// </summary>
public class ClosureNarrowingCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "closure_narrowing", interpreter)();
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

    private static void AssertAllModes(string code, string expected)
    {
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    /// <summary>
    /// 形参被闭包捕获后，在 <c>x is int</c> 分支内按窄化类型读取并参与算术。
    /// </summary>
    [Fact]
    public void CapturedParameter_IntNarrowing_MatchesAcrossModes()
    {
        const string code = """
            func noMatch(x:object) -> string {
                get <- () -> x
                if (x is int) {
                    return (x + 2).ToStr() + "," + get().ToStr()
                }
                return "no"
            }
            PrintLine(noMatch(42))
            """;

        AssertAllModes(code, "44,42\n");
    }

    /// <summary>
    /// 局部变量被闭包捕获后，在窄化分支内读取并参与算术。
    /// </summary>
    [Fact]
    public void CapturedLocal_IntNarrowing_MatchesAcrossModes()
    {
        const string code = """
            func localCapture() -> string {
                v <- 42
                get <- () -> v
                if (v is int) {
                    return (v + 2).ToStr() + "," + get().ToStr()
                }
                return "no"
            }
            PrintLine(localCapture())
            """;

        AssertAllModes(code, "44,42\n");
    }

    /// <summary>
    /// <c>x is string</c> 分支内被测捕获变量参与字符串加法，不匹配分支走动态路径。
    /// </summary>
    [Fact]
    public void CapturedParameter_StringNarrowing_MatchesAcrossModes()
    {
        const string code = """
            func strBranch(x: object) -> string {
                get <- () -> x
                if (x is string) {
                    return x + "!" + get()
                }
                return "no"
            }
            PrintLine(strBranch("hi"))
            PrintLine(strBranch(3))
            """;

        AssertAllModes(code, "hi!hi\nno\n");
    }

    /// <summary>
    /// <c>x is not int</c> 的否定分支同样按补集类型读取捕获变量。
    /// </summary>
    [Fact]
    public void CapturedParameter_NegatedNarrowing_MatchesAcrossModes()
    {
        const string code = """
            func earlyExit(x: object) -> string {
                get <- () -> x
                if (x is not int) {
                    return "not int:" + get().ToStr()
                }
                return (x + 5).ToStr() + "," + get().ToStr()
            }
            PrintLine(earlyExit(10))
            PrintLine(earlyExit("s"))
            """;

        AssertAllModes(code, "15,10\nnot int:s\n");
    }

    /// <summary>
    /// 嵌套闭包：内层 lambda 读取外层共享捕获单元时同样按窄化类型拆箱。
    /// </summary>
    [Fact]
    public void NestedClosureCapture_IntNarrowing_MatchesAcrossModes()
    {
        const string code = """
            func doubleLambda(x: object) -> string {
                outer <- () -> {
                    inner <- () -> x
                    if (x is int) {
                        return (x * 2).ToStr() + "," + inner().ToStr()
                    }
                    return "no"
                }
                return outer()
            }
            PrintLine(doubleLambda(21))
            """;

        AssertAllModes(code, "42,21\n");
    }

    /// <summary>
    /// 类方法内捕获方法局部变量，窄化分支读取参与算术。
    /// </summary>
    [Fact]
    public void ClassMethodLocalCapture_IntNarrowing_MatchesAcrossModes()
    {
        const string code = """
            class N {
                base <- 0
                func init(b: int) {
                    this.base <- b
                }
                func run() -> string {
                    own <- this.base
                    get <- () -> own
                    if (own is int) {
                        return (own + 1).ToStr() + "," + get().ToStr()
                    }
                    return "no"
                }
            }
            n <- N(41)
            PrintLine(n.run())
            """;

        AssertAllModes(code, "42,41\n");
    }
}
