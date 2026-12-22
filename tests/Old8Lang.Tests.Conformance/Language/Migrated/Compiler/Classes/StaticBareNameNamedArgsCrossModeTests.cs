
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 类体内裸静态方法名的命名实参（Todo 2063）与静态方法体内裸静态名（Todo 2058）的跨模式测试。
/// </summary>
public class StaticBareNameNamedArgsCrossModeTests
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

    /// <summary>
    /// 实例方法体内以命名实参裸名调用同类静态方法。
    /// </summary>
    [Fact]
    public void BareStaticName_WithNamedArguments_MatchesAcrossModes()
    {
        const string code = """
            class Calc {
                public static func add(a:int, b:int) -> int { return a + b }
                public func compute() -> int { return add(a: 2, b: 3) + 1 }
            }
            c <- Calc()
            PrintLine(c.compute())
            """;

        AssertAllModes(code, "6\n");
    }

    /// <summary>
    /// 静态方法体内裸名调用同类静态方法。
    /// </summary>
    [Fact]
    public void BareStaticName_InStaticMethod_MatchesAcrossModes()
    {
        const string code = """
            class A {
                public static func f() -> int { return 7 }
                public static func g() -> int { return f() + 1 }
            }
            PrintLine(A.g())
            """;

        AssertAllModes(code, "8\n");
    }

    /// <summary>
    /// 静态方法体内裸名调用同类静态方法并传位置实参。
    /// </summary>
    [Fact]
    public void BareStaticName_InStaticMethodWithArguments_MatchesAcrossModes()
    {
        const string code = """
            class B {
                public static func twice(x:int) -> int { return x * 2 }
                public static func run() -> int { return twice(3) + 1 }
            }
            PrintLine(B.run())
            """;

        AssertAllModes(code, "7\n");
    }
}
