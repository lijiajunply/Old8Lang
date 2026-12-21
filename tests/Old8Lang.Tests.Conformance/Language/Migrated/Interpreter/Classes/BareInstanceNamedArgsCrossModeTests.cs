using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Classes;

/// <summary>
/// 实例方法体内裸名调用同类实例方法并传命名实参的跨模式测试（Todo 2064）。
/// 缺陷背景：VM 的隐式 this 裸名调用只覆盖位置实参，带命名实参时退化为按全局函数
/// 名查找，报 NAME_ERROR；解释器与 IL 模式输出正常。
/// </summary>
public class BareInstanceNamedArgsCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "bare_instance_named", interpreter)();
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
    /// 实例方法体内以纯命名实参裸名调用同类实例方法。
    /// </summary>
    [Fact]
    public void BareInstanceName_WithNamedArguments_MatchesAcrossModes()
    {
        const string code = """
            class Calc {
                public func mul(a:int, b:int) -> int { return a * b }
                public func compute() -> int {
                    x <- mul(a: 2, b: 3)
                    return x + 1
                }
            }
            PrintLine(Calc().compute())
            """;

        AssertAllModes(code, "7\n");
    }

    /// <summary>
    /// 命名实参与位置实参混排，且命名实参顺序与形参顺序相反。
    /// </summary>
    [Fact]
    public void BareInstanceName_MixedPositionalAndNamed_MatchesAcrossModes()
    {
        const string code = """
            class Calc {
                public func add(a:int, b:int) -> int { return a + b }
                public func sub(a:int, b:int) -> int { return a - b }
                public func compute() -> int {
                    return add(1, b: 2) + sub(b: 2, a: 9)
                }
            }
            PrintLine(Calc().compute())
            """;

        AssertAllModes(code, "10\n");
    }

    /// <summary>
    /// 同类 private 实例方法在方法体内以命名实参裸名调用。
    /// </summary>
    [Fact]
    public void BarePrivateInstanceName_WithNamedArguments_MatchesAcrossModes()
    {
        const string code = """
            class Secret {
                private func hidden(a:int, b:int) -> int { return a * b }
                public func reveal() -> int { return hidden(a: 6, b: 7) + 1 }
            }
            PrintLine(Secret().reveal())
            """;

        AssertAllModes(code, "43\n");
    }

    /// <summary>
    /// 子类方法体内裸名命名实参调用父类实例方法。
    /// </summary>
    [Fact]
    public void BareInstanceName_InheritedFromBaseClass_MatchesAcrossModes()
    {
        const string code = """
            class Base {
                public func mul(a:int, b:int) -> int { return a * b }
            }
            class Derived extends Base {
                public func compute() -> int { return mul(a: 2, b: 3) + 1 }
            }
            PrintLine(Derived().compute())
            """;

        AssertAllModes(code, "7\n");
    }

    /// <summary>
    /// 父类方法体内的裸名命名实参调用按实际类型分派到子类重写方法。
    /// </summary>
    [Fact]
    public void BareInstanceName_VirtualDispatchInBaseMethod_MatchesAcrossModes()
    {
        const string code = """
            class Base {
                public func value(a:int, b:int) -> int { return a + b }
                public func describe() -> int { return value(a: 2, b: 3) * 10 }
            }
            class Derived extends Base {
                public func value(a:int, b:int) -> int { return a * b }
            }
            PrintLine(Derived().describe())
            """;

        AssertAllModes(code, "60\n");
    }

    /// <summary>
    /// 防回归：同类裸名静态方法调用（位置实参）仍走静态回落。
    /// </summary>
    [Fact]
    public void BareStaticName_Positional_StillResolves_MatchesAcrossModes()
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
    /// 防回归：显式 <c>this.method()</c> 命名实参与裸名形态结果一致。
    /// </summary>
    [Fact]
    public void ExplicitThisName_WithNamedArguments_MatchesAcrossModes()
    {
        const string code = """
            class Calc {
                public func mul(a:int, b:int) -> int { return a * b }
                public func compute() -> int { return this.mul(a: 2, b: 3) + 1 }
            }
            PrintLine(Calc().compute())
            """;

        AssertAllModes(code, "7\n");
    }
}
