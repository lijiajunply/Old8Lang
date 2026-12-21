using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// Todo 1581 收口回归：多级继承中同名实例字段按「名字共享一份存储」，
/// 父类方法读取字段时看到的是最派生类写入的值；类方法体内的裸方法调用
/// 在三种模式都按隐式 <c>this.method()</c> 分派（Todo 1598 补齐 IL）。
/// </summary>
public class InheritedFieldRedeclarationCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "inherited_field", interpreter)();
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

    private const string RedeclaredFieldCode = """
        class A {
            x <- 1
            func raw() -> int { return x }
        }
        class B extends A {
            x <- 2
        }
        class C extends B {
            x <- 3
        }
        c <- C()
        PrintLine(c.raw())
        """;

    [Fact]
    public void RedeclaredField_BaseMethodReadsMostDerivedValue_AcrossAllModes()
    {
        Assert.Equal("3\n", RunInterpreter(RedeclaredFieldCode));
        Assert.Equal("3\n", RunIl(RedeclaredFieldCode));
        Assert.Equal("3\n", RunVm(RedeclaredFieldCode));
    }

    private const string BareCallCode = """
        class A {
            x <- 1
            func value() -> int { return x }
            func describe() -> int { return value() + 10 }
        }
        class B extends A {
            x <- 2
            func value() -> int { return x + 20 }
        }
        class C extends B {
            x <- 3
            func value() -> int { return x + 30 }
        }
        c <- C()
        PrintLine(c.describe())
        PrintLine(c.value())
        """;

    [Fact]
    public void BareCallInClassMethod_DispatchesLikeExplicitThis_AllModes()
    {
        const string expected = "43\n33\n";
        Assert.Equal(expected, RunInterpreter(BareCallCode));
        Assert.Equal(expected, RunIl(BareCallCode));
        Assert.Equal(expected, RunVm(BareCallCode));
    }

    [Fact]
    public void ExplicitThisCallInClassMethod_AllModesAgree()
    {
        const string code = """
            class A {
                x <- 1
                func value() -> int { return x }
                func describe() -> int { return this.value() + 10 }
            }
            class B extends A {
                x <- 2
                func value() -> int { return x + 20 }
            }
            class C extends B {
                x <- 3
                func value() -> int { return x + 30 }
            }
            c <- C()
            PrintLine(c.describe())
            PrintLine(c.value())
            """;

        const string expected = "43\n33\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }
}
