using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// Todo 1598 收口回归：类方法体内的裸实例方法调用按「局部绑定 → 本类/父类实例方法 → 全局函数」
/// 解析，三种模式行为一致；IL 复用 <c>this.method()</c> 的发射路径。
/// </summary>
public class ImplicitThisMethodCallCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "implicit_this", interpreter)();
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

    private static void AssertAllModes(string expected, string code)
    {
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    private const string BareCallCode = """
        class A {
            func value() -> int {
                return 1
            }

            func describe() -> int {
                return value() + 1
            }
        }

        a <- A()
        PrintLine(a.describe())
        """;

    [Fact]
    public void BareCallInsideClassMethod_AllModes()
    {
        AssertAllModes("2\n", BareCallCode);
    }

    [Fact]
    public void BareCallInReturnStatement_AllModes()
    {
        const string code = """
            class A {
                func value() -> int {
                    return 1
                }

                func describe() -> int {
                    return value()
                }
            }

            a <- A()
            PrintLine(a.describe())
            """;

        AssertAllModes("1\n", code);
    }

    [Fact]
    public void LocalLambdaBinding_ShadowsInstanceMethod_AllModes()
    {
        const string code = """
            class A {
                func value() -> int {
                    return 1
                }

                func describe() -> int {
                    value <- () -> 50
                    return value() + 1
                }
            }

            a <- A()
            PrintLine(a.describe())
            """;

        AssertAllModes("51\n", code);
    }

    [Fact]
    public void SameNameTopLevelFunction_InstanceMethodWins_AllModes()
    {
        const string code = """
            func value() -> int {
                return 100
            }

            class A {
                func value() -> int {
                    return 1
                }

                func describe() -> int {
                    return value() + 1
                }
            }

            a <- A()
            PrintLine(a.describe())
            """;

        AssertAllModes("2\n", code);
    }

    [Fact]
    public void BareCall_MutatesCallerField_AllModes()
    {
        const string code = """
            class A {
                x <- 1
                func inc() -> void { x <- x + 1 }
                func run() -> void {
                    inc()
                    PrintLine("after=" + x.ToString())
                }
            }
            a <- A()
            a.run()
            PrintLine("final=" + a.x.ToString())
            """;

        AssertAllModes("after=2\nfinal=2\n", code);
    }

    [Fact]
    public void BareCallToMixinMethod_MutatesMixinField_AllModes()
    {
        const string code = """
            mixin Versioned {
                public version <- 1
                func IncrementVersion() -> void {
                    version <- version + 1
                }
            }
            class Document with Versioned {
                func UpdateContent() -> void {
                    IncrementVersion()
                }
            }
            d <- Document()
            d.UpdateContent()
            PrintLine(d.version.ToString())
            """;

        AssertAllModes("2\n", code);
    }
}
