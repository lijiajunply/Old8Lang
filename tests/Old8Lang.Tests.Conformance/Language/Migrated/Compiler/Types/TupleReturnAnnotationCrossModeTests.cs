using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Types;

/// <summary>
/// 元组泛型返回注解（<c>tuple&lt;...&gt;</c>）的跨模式回归：
/// 虚拟机把元组编码成 <c>Tuple&lt;object?, object?&gt;</c>，返回注解校验必须按
/// <c>VmTupleShape</c> 登记的直接元素逐项比较，不能把 <c>tuple&lt;int, int&gt;</c>
/// 当成未知自定义类型而误报。
/// </summary>
public class TupleReturnAnnotationCrossModeTests
{
    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static string RunInterpreter(string code)
    {
        var interp = new LangInterpreter();
        return Capture(() => interp.Build(code).Run(interp.Manager));
    }

    private static string RunIl(string code)
    {
        var ilInterp = new LangInterpreter();
        var output = Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "tuple-ret", ilInterp)());
        return string.Join('\n', output.Split('\n').Where(line =>
            !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));
    }

    private static string RunVm(string code)
    {
        return Capture(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(new BytecodeCompiler().Compile(new LangInterpreter().Build(code)))
                .Execute());
    }

    private static void AssertAllModes(string code, string expected)
    {
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void TupleIntReturnAnnotation_IsAcceptedByAllModes()
    {
        const string code = """
            func pair() -> tuple<int, int> {
                return (1, 2)
            }
            p <- pair()
            PrintLine(p[0] + p[1])
            """;

        AssertAllModes(code, "3\n");
    }

    [Fact]
    public void TupleMixedElementReturnAnnotation_ChecksElementsInAllModes()
    {
        const string code = """
            func mixed() -> tuple<string, int> {
                return ("a", 2)
            }
            m <- mixed()
            PrintLine(m[0] + ":" + m[1].ToStr())

            func nested() -> tuple<tuple<int, int>, string> {
                return ((4, 5), "ok")
            }
            n <- nested()
            PrintLine(n[0][0] + n[0][1])
            PrintLine(n[1])
            """;

        AssertAllModes(code, "a:2\n9\nok\n");
    }

    [Fact]
    public void GenericTupleReturnAnnotation_IsAcceptedByAllModes()
    {
        const string code = """
            func make<T>(a: T, b: T) -> tuple<T, T> {
                return (a, b)
            }
            q <- make(1, 2)
            PrintLine(q[0] + q[1])
            """;

        AssertAllModes(code, "3\n");
    }

    [Fact]
    public void TupleUnionReturnAnnotation_DoesNotRegressVm()
    {
        // 解释器目前对 `tuple<int, int> | null` 的返回注解仍判为不兼容（既有缺口，不随本修复处理），
        // 这里只锁定 VM 与 IL 的既有一致行为。
        const string code = """
            func maybe(flag: bool) -> tuple<int, int> | null {
                if flag {
                    return (7, 8)
                }
                return null
            }
            a <- maybe(true)
            b <- maybe(false)
            PrintLine(a[0] + a[1])
            PrintLine(b == null)
            """;

        const string expected = "15\ntrue\n";
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void TupleReturnAnnotation_NonTupleReturn_StillReportsVmTypeError()
    {
        const string code = """
            func bad() -> tuple<int, int> {
                return 5
            }
            PrintLine(bad())
            """;

        Assert.Throws<TypeError>(() => RunInterpreter(code));
        var error = Assert.Throws<TypeError>(() => RunVm(code));
        Assert.Contains("tuple<int, int>", error.Message);
    }

    [Fact]
    public void TupleReturnAnnotation_WrongElementType_StillReportsVmTypeError()
    {
        const string code = """
            func wrong() -> tuple<int, string> {
                return (1, 2)
            }
            PrintLine(wrong())
            """;

        var error = Assert.Throws<TypeError>(() => RunVm(code));
        Assert.Contains("tuple<int, string>", error.Message);
    }
}
