using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.VirtualMachine.Classes;

/// <summary>
/// 批次 49 回归：类/mixin 方法体内对后声明方法做裸名前向调用，三模式一致。
/// </summary>
/// <remarks>
/// 裸名调用的编译期解析要能在「被调方法写在调用方之后」时命中方法表。类方法由
/// <c>DeclareClass</c> 先登记全部签名再编译方法体（批次 47），普通类形态已可前向；
/// mixin 方法此前仍按声明顺序「编译一个登记一个」，且类链查询不认 mixin，
/// 方法体内的裸名前向调用会退化成全局名，运行期报 NAME_ERROR。现在 mixin 同样
/// 先登记方法签名再编译方法体，并让裸名解析沿 mixin 自身与父 mixin 的方法表查找，
/// 实例方法按 <c>this</c> 接收者分派。位置实参、命名实参、语句形式都要覆盖。
/// </remarks>
public class ForwardBareNameMethodCallCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "forward_bare_name_method", interpreter)();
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

    [Fact]
    public void ClassMethod_CallsLaterMethodByBareName_AllModes()
    {
        // 实例方法 first 里裸名调用写在它后面的 second：VM 必须按 this 接收者分派。
        const string code = """
            class Holder {
                func first() -> int {
                    return second()
                }

                func second() -> int {
                    return 7
                }
            }

            h <- Holder()
            PrintLine(h.first())
            """;

        AssertAllModes("7\n", code);
    }

    [Fact]
    public void ClassMethod_CallsLaterMethodWithNamedArguments_AllModes()
    {
        // 命名实参的裸名前向调用与显式 this.add(left: …) 同形态。
        const string code = """
            class Calc {
                func total() -> int {
                    return add(left: 3, right: 4)
                }

                func add(left: int, right: int) -> int {
                    return left + right
                }
            }

            c <- Calc()
            PrintLine(c.total())
            """;

        AssertAllModes("7\n", code);
    }

    [Fact]
    public void ClassMethod_CallsLaterVoidMethodAsStatement_AllModes()
    {
        // 语句形式的裸名调用走 FuncRunStatement 分支，前向引用同样要命中。
        const string code = """
            class Holder {
                func first() -> void {
                    second()
                    PrintLine("after")
                }

                func second() -> void {
                    PrintLine("second")
                }
            }

            Holder().first()
            """;

        AssertAllModes("second\nafter\n", code);
    }

    [Fact]
    public void ClassMethods_MutualBareNameRecursion_AllModes()
    {
        // 两个方法以裸名互相调用：任一方编译时对方都必须已在方法表里。
        const string code = """
            class Counter {
                func down(n: int) -> int {
                    if n <= 0 {
                        return 0
                    }
                    return up(n - 1)
                }

                func up(n: int) -> int {
                    if n <= 0 {
                        return 1
                    }
                    return down(n - 1)
                }
            }

            PrintLine(Counter().down(4).ToStr() + "|" + Counter().up(4).ToStr())
            """;

        AssertAllModes("0|1\n", code);
    }

    [Fact]
    public void MixinMethod_CallsLaterMethodByBareName_AllModes()
    {
        // mixin 方法体里的裸名前向调用：编译期沿 mixin 方法表解析，运行期经实现类分派。
        const string code = """
            mixin Greeter {
                func greet() -> string {
                    return "hi " + name()
                }

                func name() -> string {
                    return "o8"
                }
            }

            class Person with Greeter {
            }

            PrintLine(Person().greet())
            """;

        AssertAllModes("hi o8\n", code);
    }

    [Fact]
    public void MixinMethod_CallsLaterMethodWithNamedArguments_AllModes()
    {
        const string code = """
            mixin Adder {
                func total() -> int {
                    return add(left: 3, right: 4)
                }

                func add(left: int, right: int) -> int {
                    return left + right
                }
            }

            class Calc with Adder {
            }

            PrintLine(Calc().total())
            """;

        AssertAllModes("7\n", code);
    }
}
