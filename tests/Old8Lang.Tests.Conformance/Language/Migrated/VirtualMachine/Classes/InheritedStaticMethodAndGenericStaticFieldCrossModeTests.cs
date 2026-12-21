using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.VirtualMachine.Classes;

/// <summary>
/// 批次 46 回归：VM 的类继承静态成员对齐。
/// </summary>
/// <remarks>
/// 两个缺陷都表现为「解释器/IL 能跑、VM 报错」：
/// 1. 经子类名调用继承的静态方法报 METHOD_NOT_FOUND_ERROR（非泛型父类与泛型父类特化皆然）；
/// 2. 泛型类静态方法体内裸名读写静态字段报 NAME_ERROR（静态字段声明在未特化外壳类上）。
/// 三种执行模式输出逐行一致。
/// </remarks>
public class InheritedStaticMethodAndGenericStaticFieldCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "inherited_static_method", interpreter)();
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
    public void InheritedStaticMethod_ThroughChildClassName_AllModes()
    {
        // 子类没有重声明时，B.bump() / B.tag() 沿父链落到 A 的静态方法；A.bump() 不回归。
        const string code = """
            class A {
                static func bump() {
                    PrintLine("A.bump")
                }

                static func tag() -> string {
                    return "A"
                }
            }

            class B extends A {
            }

            B.bump()
            PrintLine(B.tag())
            A.bump()
            """;

        AssertAllModes("A.bump\nA\nA.bump\n", code);
    }

    [Fact]
    public void InheritedStaticMethodBody_ReadWriteParentStaticField_AllModes()
    {
        // 批次 47：执行继承来的父类静态方法时，裸名静态字段按方法声明类解析；
        // 解释器原先把静态方法帧绑到接收者类，读不到父类静态字段。
        const string code = """
            class A {
                static count <- 5

                static func read() -> int {
                    return count
                }

                static func bump() -> void {
                    count <- count + 1
                }
            }

            class B extends A {
            }

            PrintLine(B.read())
            B.bump()
            PrintLine(A.count)
            PrintLine(B.read())
            """;

        AssertAllModes("5\n6\n6\n", code);
    }

    [Fact]
    public void InheritedStaticMethod_FromBareGenericParent_AllModes()
    {
        // class B extends Box：父类按 Box 的 object 特化（Box$object）作为基类，静态方法随之上溯。
        const string code = """
            class Box<T> {
                static func stamp() {
                    PrintLine("Box.stamp")
                }

                static func name() -> string {
                    return "Box"
                }
            }

            class B extends Box {
            }

            B.stamp()
            PrintLine(B.name())
            Box.stamp()
            """;

        AssertAllModes("Box.stamp\nBox\nBox.stamp\n", code);
    }

    [Fact]
    public void InheritedStaticMethod_FromGenericChildSpecialization_AllModes()
    {
        // C<T> extends Box<T>：C<int> 的父链指向 Box$int，静态方法在特化层仍可取到。
        const string code = """
            class Box<T> {
                static func stamp() {
                    PrintLine("Box.stamp")
                }

                static func pay(v: T) -> T {
                    return v
                }
            }

            class C<T> extends Box<T> {
            }

            C<int>.stamp()
            PrintLine(C<int>.pay(7))
            PrintLine(C<string>.pay("s"))
            """;

        AssertAllModes("Box.stamp\n7\ns\n", code);
    }

    [Fact]
    public void ChildRedeclaredStaticMethod_ShadowsParent_AllModes()
    {
        const string code = """
            class A {
                static func who() -> string {
                    return "A"
                }
            }

            class B extends A {
                static func who() -> string {
                    return "B"
                }
            }

            PrintLine(A.who())
            PrintLine(B.who())
            """;

        AssertAllModes("A\nB\n", code);
    }

    [Fact]
    public void GenericStaticMethod_BareStaticFieldReadWrite_AllModes()
    {
        // 泛型类静态方法体里的裸名 count 落到未特化外壳 Holder：
        // Holder<int>.count 与 Holder.count 读同一份存储，写入可回读。
        const string code = """
            class Holder<T> {
                static count <- 0

                static func bump() {
                    count <- count + 1
                }

                static func get() -> int {
                    return count
                }
            }

            Holder<int>.bump()
            Holder<int>.bump()
            PrintLine(Holder<int>.count)
            PrintLine(Holder.count)
            PrintLine(Holder<int>.get())
            Holder.bump()
            PrintLine(Holder.count)
            """;

        AssertAllModes("2\n2\n2\n3\n", code);
    }

    [Fact]
    public void GenericInstanceMethod_BareStaticFieldReadWrite_AllModes()
    {
        // 同一条静态存储：泛型实例方法体里的裸名写入对静态方法与限定名可见。
        const string code = """
            class Holder<T> {
                static count <- 0

                func poke() -> int {
                    count <- count + 1
                    return count
                }

                static func total() -> int {
                    return count
                }
            }

            h <- Holder<int>()
            PrintLine(h.poke())
            PrintLine(h.poke())
            PrintLine(Holder<int>.count)
            PrintLine(Holder.count)
            PrintLine(Holder<int>.total())
            """;

        AssertAllModes("1\n2\n2\n2\n2\n", code);
    }

    [Fact]
    public void InstanceDispatchAndInheritedStaticCall_Unaffected_AllModes()
    {
        // 实例方法仍按虚分派（子类覆盖生效，super 回父类），静态方法按子类名上溯。
        const string code = """
            class A {
                func label() -> string {
                    return "A"
                }

                static func kind() -> string {
                    return "static-A"
                }
            }

            class B extends A {
                func label() -> string {
                    return "B+" + super.label()
                }
            }

            b <- B()
            PrintLine(b.label())
            PrintLine(B.kind())
            """;

        AssertAllModes("B+A\nstatic-A\n", code);
    }
}
