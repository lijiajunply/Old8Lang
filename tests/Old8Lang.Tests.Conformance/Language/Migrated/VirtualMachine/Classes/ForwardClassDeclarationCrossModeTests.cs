using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.VirtualMachine.Classes;

/// <summary>
/// 批次 47 回归：类声明前向引用（子类写在父类之前）在三模式下一致。
/// </summary>
/// <remarks>
/// VM 的类表原按源码顺序构建，子类方法体在父类登记之前就编译：方法体里的裸字段名、
/// 隐式 <c>this.method()</c> 与继承来的 <c>init</c> 都会退化成全局名，运行期报 NAME_ERROR。
/// 现在先登记同文件全部类元数据与方法签名，再统一编译方法体；解释器是基准。
/// 普通父类、泛型父类（含「非泛型子类继承写在后面的泛型父类」）、三级父链都要覆盖。
/// 互相继承（A extends B / B extends A）在 VM 报可捕获的语言错误，不能挂死。
/// </remarks>
public class ForwardClassDeclarationCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "forward_class_declaration", interpreter)();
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
    public void PlainChildBeforeParent_InheritsFieldMethodAndInit_AllModes()
    {
        // 子类先声明且自身不声明 val：方法体裸名 val、继承来的 init 都要沿父链解析。
        const string code = """
            class IntBox extends Box {
                extra: int <- 2

                func total() {
                    return val + extra
                }
            }

            class Box {
                val: int

                func init(v: int) {
                    val <- v
                }

                func label() -> string {
                    return "Box"
                }
            }

            b <- IntBox(5)
            PrintLine(b.total())
            PrintLine(b.label())
            PrintLine(b.val)
            """;

        AssertAllModes("7\nBox\n5\n", code);
    }

    [Fact]
    public void ChildBeforeParent_SuperAndImplicitThisCallLaterMethod_AllModes()
    {
        // 子类方法里的 hello() 是隐式 this 调用，super.hello() 走父链；父类写在最后。
        const string code = """
            class Child extends Parent {
                func hello() -> string {
                    return "child+" + super.hello()
                }

                func both() -> string {
                    return hello() + "/" + tag()
                }
            }

            class Parent {
                func hello() -> string {
                    return "parent"
                }

                func tag() -> string {
                    return "P"
                }
            }

            PrintLine(Child().both())
            """;

        AssertAllModes("child+parent/P\n", code);
    }

    [Fact]
    public void ChildBeforeParent_InheritsStaticMethodAndStaticField_AllModes()
    {
        // 静态方法/字段挂在父类上：实例方法体内裸名与 Child.tag() / Child.count 都要上溯父链。
        const string code = """
            class Child extends Parent {
                func read() -> int {
                    return count
                }

                func tagOfParent() -> string {
                    return tag()
                }
            }

            class Parent {
                static count <- 5

                static func tag() -> string {
                    return "P"
                }
            }

            c <- Child()
            PrintLine(c.read())
            PrintLine(c.tagOfParent())
            PrintLine(Child.count)
            PrintLine(Child.tag())
            """;

        AssertAllModes("5\nP\n5\nP\n", code);
    }

    [Fact]
    public void GenericChildBeforePlainParent_InterpreterAndVmAgree()
    {
        // class Holder<T> extends Box 写在 Box 之前：特化类 Holder$int 的父链指向 Box。
        // IL 后端在该形态仍把继承方法当无返回值（批次 45 §5.1 遗留的 IL 侧前向引用限制），
        // 这里只对齐解释器与 VM，IL 缺口单独跟踪。
        const string code = """
            class Holder<T> extends Box {
                extra: int <- 4

                func total() {
                    return val + extra
                }
            }

            class Box {
                val: int <- 3
            }

            h <- Holder<int>()
            PrintLine(h.total())
            PrintLine(h.val)
            """;

        const string expected = "7\n3\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void NonGenericChildBeforeGenericParent_AllModes()
    {
        // 非泛型子类继承写在后面的泛型父类：父类按 object 特化（Box$object），
        // 字段与方法沿特化父链解析。
        const string code = """
            class IntBox extends Box {
                extra: int <- 2

                func total() {
                    return val + extra
                }
            }

            class Box<T> {
                val: T <- 3
            }

            b <- IntBox()
            PrintLine(b.total())
            PrintLine(b.val)
            """;

        AssertAllModes("5\n3\n", code);
    }

    [Fact]
    public void NonGenericChildBeforeGenericParent_SharedGenericStaticStorage_InterpreterAndVmAgree()
    {
        // 子类先声明时，父类特化（Box$object）在泛型外壳登记之前就已生成；
        // 外壳登记后要回填共享静态值字典，否则子类静态读写与 Box.count 各写各的。
        // IL 后端在该形态仍不支持（与 GenericChildBeforePlainParent 同一条遗留限制）。
        const string code = """
            class IntBox extends Box {
                func bump() {
                    count <- count + 1
                }

                func read() {
                    return count
                }
            }

            class Box<T> {
                static count <- 0
            }

            b <- IntBox()
            b.bump()
            b.bump()
            PrintLine(b.read())
            PrintLine(IntBox.count)
            PrintLine(Box.count)
            """;

        const string expected = "2\n2\n2\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void ThreeLevelChain_DeclaredChildFirst_AllModes()
    {
        // 三级父链全部倒序声明：C -> B -> A，字段分散在祖父与父类上。
        const string code = """
            class C extends B {
                func sum() {
                    return a + b + c
                }
            }

            class B extends A {
                b <- 2
            }

            class A {
                a <- 3
                c <- 4
            }

            PrintLine(C().sum())
            """;

        AssertAllModes("9\n", code);
    }

    [Fact]
    public void MutualInheritance_ReportsCatchableLanguageError()
    {
        // 解释器在该形态下是运行期栈溢出；VM 必须在编译期报可捕获的语言错误而不是挂死。
        const string code = """
            class A extends B {
            }

            class B extends A {
            }

            PrintLine(A())
            """;

        var error = Assert.Throws<TypeError>(() =>
        {
            var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
            new VM(bytecode).Execute();
        });

        Assert.Contains("继承链存在循环", error.Message);
        Assert.Contains("B -> A -> B", error.Message);
    }
}
