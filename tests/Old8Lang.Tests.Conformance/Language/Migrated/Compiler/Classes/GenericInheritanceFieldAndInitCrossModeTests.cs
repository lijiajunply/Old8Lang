using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 批次 44 回归：泛型父类继承的初值、继承来的构造函数与解析期契约。
/// <list type="bullet">
/// <item>子类未声明 <c>init</c> 时沿用父类构造（VM 只查本类 Methods 会漏掉继承的 init）。</item>
/// <item>泛型父类字段注解按 <c>extends Box&lt;T&gt;</c> 实参替换，IL 特化类构造函数写入模板初值。</item>
/// <item><c>extends Box</c> 省略实参时按位置绑定子类类型参数。</item>
/// <item>非泛型类直接继承泛型特化 <c>extends Box&lt;int&gt;</c> 解析期拒绝。</item>
/// </list>
/// </summary>
public class GenericInheritanceFieldAndInitCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "generic_inherit_field", interpreter)();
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

    private const string InheritedInitCode = """
        class Base {
            val: int <- 3
            func init() {
                val <- 7
            }
        }
        class Child extends Base {
        }
        PrintLine(Child().val)
        """;

    [Fact]
    public void InheritedConstructorWithoutOwnInit_AcrossAllModes()
    {
        Assert.Equal("7\n", RunInterpreter(InheritedInitCode));
        Assert.Equal("7\n", RunIl(InheritedInitCode));
        Assert.Equal("7\n", RunVm(InheritedInitCode));
    }

    private const string GenericParentFieldCode = """
        class Box<T> {
            val: T <- 3
            func get() -> T {
                return val
            }
        }
        class Child<T> extends Box<T> {
            func set(v: T) {
                val <- v
            }
        }
        c <- Child<int>()
        PrintLine(c.get())
        PrintLine(c.val)
        c.set(9)
        PrintLine(c.get())
        """;

    [Fact]
    public void GenericParentFieldInitialValueAndWrite_AcrossAllModes()
    {
        Assert.Equal("3\n3\n9\n", RunInterpreter(GenericParentFieldCode));
        Assert.Equal("3\n3\n9\n", RunIl(GenericParentFieldCode));
        Assert.Equal("3\n3\n9\n", RunVm(GenericParentFieldCode));
    }

    private const string BareGenericParentCode = """
        class Box<T> {
            val: T <- 3
        }
        class Child<T> extends Box {
        }
        PrintLine(Child<int>().val)
        """;

    [Fact]
    public void BareGenericParentBinding_AcrossAllModes()
    {
        Assert.Equal("3\n", RunInterpreter(BareGenericParentCode));
        Assert.Equal("3\n", RunIl(BareGenericParentCode));
        Assert.Equal("3\n", RunVm(BareGenericParentCode));
    }

    private const string GenericParentInitCode = """
        class Box<T> {
            val: T <- 0
            func init(v: T) {
                val <- v
            }
        }
        class Child<T> extends Box<T> {
        }
        PrintLine(Child<int>(5).val)
        """;

    [Fact]
    public void GenericSpecializedChildInheritedInit_AcrossAllModes()
    {
        // VM 曾只查特化类自身 Methods，漏掉父类特化（Box$int）的 init，字段停在默认值 0。
        Assert.Equal("5\n", RunInterpreter(GenericParentInitCode));
        Assert.Equal("5\n", RunIl(GenericParentInitCode));
        Assert.Equal("5\n", RunVm(GenericParentInitCode));
    }

    [Fact]
    public void NonGenericChildOfSpecializedGenericParent_RejectedInAllModes()
    {
        const string code = """
            class Box<T> {
                val: T
            }
            class IntBox extends Box<int> {
            }
            """;

        Assert.ThrowsAny<SyntaxError>(() => new LangInterpreter().Build(code));

        Assert.ThrowsAny<SyntaxError>(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "generic_inherit_reject", interpreter);
        });

        Assert.ThrowsAny<SyntaxError>(() =>
            new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
    }
}
