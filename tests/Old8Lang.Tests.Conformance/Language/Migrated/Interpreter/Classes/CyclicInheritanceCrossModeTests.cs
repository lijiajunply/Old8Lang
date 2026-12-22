using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Classes;

/// <summary>
/// 循环继承检测的回归测试。
/// 缺陷背景：类模板沿父类/接口/Mixin 链递归建表时没有成环保护，
/// <c>class A extends B</c> 与 <c>class B extends A</c> 互继承会栈溢出，进程直接崩溃。
/// 修复后解释模式在语言层抛可捕获的 TYPE_ERROR，合法前向/多级/接口继承不受影响。
/// </summary>
public class CyclicInheritanceCrossModeTests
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

    [Fact]
    public void MutualInheritance_ThrowsCatchableTypeErrorInInterpreter()
    {
        const string code = """
            try {
                a <- A()
                PrintLine("ok")
            } catch (e) {
                PrintLine(e.ErrorCode)
                PrintLine(e.Message)
            }
            class A extends B { }
            class B extends A { }
            """;

        var output = RunInterpreter(code);
        Assert.DoesNotContain("ok", output);
        Assert.StartsWith("TYPE_ERROR\n", output);
        Assert.Contains("循环继承", output);
    }

    [Fact]
    public void SelfInheritance_ThrowsCatchableTypeErrorInInterpreter()
    {
        const string code = """
            try {
                a <- A()
            } catch (e) {
                PrintLine(e.ErrorCode)
                PrintLine(e.Message)
            }
            class A extends A { }
            """;

        var output = RunInterpreter(code);
        Assert.StartsWith("TYPE_ERROR\n", output);
        Assert.Contains("循环继承", output);
    }

    [Fact]
    public void MutualInheritance_UncaughtErrorIsLanguageTypeError()
    {
        const string code = """
            a <- A()
            class A extends B { }
            class B extends A { }
            """;

        var error = Assert.ThrowsAny<Old8Exception>(() => RunInterpreter(code));
        Assert.Equal("TYPE_ERROR", error.ErrorCode);
        Assert.Contains("循环继承", error.Message);
    }

    [Fact]
    public void LegalMultiLevelInheritance_MatchesAcrossModes()
    {
        const string code = """
            class C {
                public func ping() -> string { return "c" }
            }
            class B extends C {
            }
            class A extends B {
            }
            a <- A()
            PrintLine(a.ping())
            """;

        AssertAllModes(code, "c\n");
    }

    [Fact]
    public void LegalForwardDeclaration_MatchesAcrossModes()
    {
        const string code = """
            a <- A()
            PrintLine(a.ping())
            class B {
                public func ping() -> string { return "forward" }
            }
            class A extends B {
            }
            """;

        AssertAllModes(code, "forward\n");
    }

    [Fact]
    public void LegalInterfaceImplementation_MatchesAcrossModes()
    {
        const string code = """
            interface Named {
                func name() -> string
            }
            class Thing implements Named {
                public func name() -> string { return "thing" }
            }
            t <- Thing()
            PrintLine(t.name())
            """;

        AssertAllModes(code, "thing\n");
    }
}
