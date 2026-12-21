using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 批次 45 回归：非泛型子类继承裸泛型父类（<c>class IntBox extends Box</c>）。
/// <list type="bullet">
/// <item>缺少实参的类型参数按动态类型处理：IL 用 <c>Box_Object</c>、VM 用 <c>Box$object</c> 特化父类。</item>
/// <item>父类字段初值、父类方法裸名访问字段、父类 init、形参/返回注解里的 T 三模式一致。</item>
/// <item>父类带静态成员时子类仍继承实例字段（不能继承只含静态成员的静态外壳）。</item>
/// <item>父类类型参数约束不接受 object 时三模式统一 TYPE_ERROR。</item>
/// </list>
/// </summary>
public class BareGenericParentInheritanceCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "bare_generic_parent", interpreter)();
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

    private const string FieldAndMethodCode = """
        class Box<T> {
            val: T <- 3

            func label() -> string {
                return "box:" + val.ToStr()
            }
        }
        class IntBox extends Box {
            func double() -> object {
                return val * 2
            }
        }
        b <- IntBox()
        PrintLine(b.val)
        b.val <- 7
        PrintLine(b.val)
        PrintLine(b.double())
        PrintLine(b.label())
        PrintLine(b.val.ToStr())
        """;

    [Fact]
    public void BareGenericParentFieldAndMethods_AcrossAllModes()
    {
        const string expected = "3\n7\n14\nbox:7\n7\n";
        Assert.Equal(expected, RunInterpreter(FieldAndMethodCode));
        Assert.Equal(expected, RunIl(FieldAndMethodCode));
        Assert.Equal(expected, RunVm(FieldAndMethodCode));
    }

    private const string InheritedInitCode = """
        class Box<T> {
            val: T <- 3

            func init(v: T) {
                val <- v
            }

            func get() -> T {
                return val
            }
        }
        class IntBox extends Box {
            func plus(n: int) -> object {
                return val + n
            }
        }
        b <- IntBox(11)
        PrintLine(b.val)
        b.val <- 5
        PrintLine(b.get())
        PrintLine(b.plus(10))
        """;

    [Fact]
    public void BareGenericParentInheritedInit_AcrossAllModes()
    {
        const string expected = "11\n5\n15\n";
        Assert.Equal(expected, RunInterpreter(InheritedInitCode));
        Assert.Equal(expected, RunIl(InheritedInitCode));
        Assert.Equal(expected, RunVm(InheritedInitCode));
    }

    private const string TypeParameterAnnotationCode = """
        class Box<T> {
            val: T <- 3

            func set(v: T) {
                val <- v
            }

            func get() -> T {
                return val
            }
        }
        class IntBox extends Box {
        }
        b <- IntBox()
        PrintLine(b.get())
        b.set(9)
        PrintLine(b.val)
        b.set("hi")
        PrintLine(b.get())
        """;

    [Fact]
    public void BareGenericParentTypeParameterAnnotations_AreDynamicAcrossAllModes()
    {
        const string expected = "3\n9\nhi\n";
        Assert.Equal(expected, RunInterpreter(TypeParameterAnnotationCode));
        Assert.Equal(expected, RunIl(TypeParameterAnnotationCode));
        Assert.Equal(expected, RunVm(TypeParameterAnnotationCode));
    }

    private const string StaticShellCode = """
        class Box<T> {
            static stamp: int <- 5
            val: T <- 3
        }
        class IntBox extends Box {
            func double() -> object {
                return val * 2
            }
        }
        b <- IntBox()
        PrintLine(b.val)
        PrintLine(b.double())
        PrintLine(Box.stamp)
        """;

    [Fact]
    public void BareGenericParentWithStaticMembers_StillInheritsInstanceFields()
    {
        // IL 为带静态成员的泛型类生成只含静态成员的「静态外壳」，子类不能继承那层外壳。
        const string expected = "3\n6\n5\n";
        Assert.Equal(expected, RunInterpreter(StaticShellCode));
        Assert.Equal(expected, RunIl(StaticShellCode));
        Assert.Equal(expected, RunVm(StaticShellCode));
    }

    private const string ThreeLevelCode = """
        class Root {
            tag: string <- "root"
        }
        class Box<T> extends Root {
            val: T <- 3
        }
        class IntBox extends Box {
        }
        b <- IntBox()
        PrintLine(b.tag)
        PrintLine(b.val)
        """;

    [Fact]
    public void BareGenericParentInThreeLevelChain_AcrossAllModes()
    {
        const string expected = "root\n3\n";
        Assert.Equal(expected, RunInterpreter(ThreeLevelCode));
        Assert.Equal(expected, RunIl(ThreeLevelCode));
        Assert.Equal(expected, RunVm(ThreeLevelCode));
    }

    private const string ConstrainedParentCode = """
        class Num<T> where T: struct {
            val: T <- 3
        }
        class IntNum extends Num {
        }
        PrintLine(IntNum().val)
        """;

    [Fact]
    public void BareGenericParentWithIncompatibleConstraint_RejectedInAllModes()
    {
        // object 不满足 struct 约束：三模式统一 TYPE_ERROR，并提示让子类声明类型参数。
        // 错误文本里的类型名走语言层写法（object），不暴露 CLR 名称（Object）。
        var errors = new[]
        {
            Assert.ThrowsAny<TypeError>(() => RunInterpreter(ConstrainedParentCode)),
            Assert.ThrowsAny<TypeError>(() => RunIl(ConstrainedParentCode)),
            Assert.ThrowsAny<TypeError>(() => RunVm(ConstrainedParentCode))
        };

        foreach (var error in errors)
        {
            Assert.Contains("'object'", error.Message);
            Assert.DoesNotContain("'Object'", error.Message);
        }
    }

    private const string GenericChildRegressionCode = """
        class Box<T> {
            val: T <- 3
        }
        class Explicit<T> extends Box<T> {
        }
        class Positional<T> extends Box {
        }
        PrintLine(Explicit<int>().val)
        PrintLine(Positional<int>().val)
        """;

    [Fact]
    public void GenericChildDeclarations_StillWorkAcrossAllModes()
    {
        const string expected = "3\n3\n";
        Assert.Equal(expected, RunInterpreter(GenericChildRegressionCode));
        Assert.Equal(expected, RunIl(GenericChildRegressionCode));
        Assert.Equal(expected, RunVm(GenericChildRegressionCode));
    }
}
