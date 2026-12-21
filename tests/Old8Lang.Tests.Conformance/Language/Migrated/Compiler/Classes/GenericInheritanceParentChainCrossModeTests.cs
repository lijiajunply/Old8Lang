using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 批次 42 回归：泛型子类特化的父链元数据。
/// VM 的 <c>GenerateSpecializedClass</c> 曾把 <c>parentClassName</c> 固定写成 null，
/// <c>class Derived&lt;T&gt; extends Base</c> 的特化类因此看不到父类成员（字段布局与
/// 方法查找都沿 BaseClassName 上溯）。这里按三模式对齐：
/// 泛型子类继承非泛型父类、覆盖父类方法、以及泛型子类继承泛型父类。
/// </summary>
public class GenericInheritanceParentChainCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "generic_inheritance_parent", interpreter)();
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

    private const string NonGenericParentCode = """
        class Base {
            public val:int <- 10

            public func describe() -> string {
                return "base:" + val.ToString()
            }
        }

        class Derived<T> extends Base {
            public extra:T <- 0

            public func setExtra(v: T) {
                extra <- v
            }

            public func getExtra() -> T {
                return extra
            }
        }

        d <- Derived<int>()
        PrintLine(d.describe())
        PrintLine(d.val)
        d.setExtra(42)
        PrintLine(d.getExtra())
        PrintLine(d.describe())
        """;

    [Fact]
    public void GenericChildOfNonGenericParent_InheritsFieldAndMethod_AcrossAllModes()
    {
        const string expected = "base:10\n10\n42\nbase:10\n";
        Assert.Equal(expected, RunInterpreter(NonGenericParentCode));
        Assert.Equal(expected, RunIl(NonGenericParentCode));
        Assert.Equal(expected, RunVm(NonGenericParentCode));
    }

    private const string OverrideCode = """
        class Base {
            public func hello() -> string {
                return "base"
            }

            public func baseOnly() -> string {
                return "base-only"
            }
        }

        class Derived<T> extends Base {
            public func hello() -> string {
                return "derived"
            }
        }

        d <- Derived<int>()
        PrintLine(d.hello())
        PrintLine(d.baseOnly())
        """;

    [Fact]
    public void GenericChild_OverridesBaseMethod_AndKeepsUnoverriddenBaseMethod_AcrossAllModes()
    {
        const string expected = "derived\nbase-only\n";
        Assert.Equal(expected, RunInterpreter(OverrideCode));
        Assert.Equal(expected, RunIl(OverrideCode));
        Assert.Equal(expected, RunVm(OverrideCode));
    }

    private const string GenericParentCode = """
        class BaseBox<T> {
            public baseVal:T

            public func getBase() -> T {
                return baseVal
            }

            public func setBase(v: T) {
                baseVal <- v
            }
        }

        class JumboBox<T> extends BaseBox<T> {
            public tag:T <- 0
        }

        b <- JumboBox<int>()
        b.setBase(7)
        PrintLine(b.getBase())
        PrintLine(b.baseVal)
        """;

    [Fact]
    public void GenericChildOfGenericParent_InheritsMethodsAndField_AcrossAllModes()
    {
        const string expected = "7\n7\n";
        Assert.Equal(expected, RunInterpreter(GenericParentCode));
        Assert.Equal(expected, RunIl(GenericParentCode));
        Assert.Equal(expected, RunVm(GenericParentCode));
    }
}
