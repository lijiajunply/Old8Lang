using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Classes;

/// <summary>
/// 类体内裸静态方法名的跨模式测试（Todo 2048）。
/// 缺陷背景：VM 的裸名调用只查函数与类构造，不回落当前类静态方法表，
/// 实例方法体内写 <c>f()</c> 报 NAME_ERROR，而 <c>-f</c>/<c>-il</c> 输出正常。
/// </summary>
public class BareStaticNameCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "bare_static", interpreter)();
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
    /// 实例方法体内裸名调用同类 public 静态方法。
    /// </summary>
    [Fact]
    public void BareStaticName_InInstanceMethod_MatchesAcrossModes()
    {
        const string code = """
            class A {
                public static func f() -> int { return 7 }
                public func poke() -> int { return f() + 1 }
            }
            a <- A()
            PrintLine(a.poke())
            """;

        AssertAllModes(code, "8\n");
    }

    /// <summary>
    /// 实例方法体内裸名调用同类 private 静态方法。
    /// </summary>
    [Fact]
    public void BarePrivateStaticName_InInstanceMethod_MatchesAcrossModes()
    {
        const string code = """
            class Secret {
                private static func hidden() -> int { return 41 }
                public func reveal() -> int { return hidden() + 1 }
            }
            s <- Secret()
            PrintLine(s.reveal())
            """;

        AssertAllModes(code, "42\n");
    }

    /// <summary>
    /// 裸名静态调用带位置实参。
    /// </summary>
    [Fact]
    public void BareStaticName_WithArguments_MatchesAcrossModes()
    {
        const string code = """
            class Calc {
                public static func add(a:int, b:int) -> int { return a + b }
                public func compute() -> int { return add(2, 3) + 1 }
            }
            c <- Calc()
            PrintLine(c.compute())
            """;

        AssertAllModes(code, "6\n");
    }
}
