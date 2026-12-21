using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 批次 43 回归：父类方法体内的裸名实例方法调用要按运行期接收者分派。
/// 泛型特化类（<c>Derived&lt;T&gt;</c>）的实例方法此前只标 <c>Public</c>，不占父类虚表槽位，
/// 父类方法体内的 <c>hello()</c> 因此静态落到父类实现；解释器/VM 按子类覆盖分派。
/// </summary>
public class ParentMethodImplicitOverrideDispatchCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "parent_bare_override", interpreter)();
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

    /// <summary>任务探针：非泛型父类方法内裸调被子类覆盖的方法。</summary>
    private const string NonGenericOverrideCode = """
        class A {
            func hello() -> string { return "base" }
            func callHello() -> string { return hello() }
        }
        class B extends A {
            func hello() -> string { return "derived" }
        }
        PrintLine(B().callHello())
        """;

    [Fact]
    public void NonGenericChild_ParentMethodBareCall_DispatchesToOverride_AcrossAllModes()
    {
        AssertAllModes("derived\n", NonGenericOverrideCode);
    }

    /// <summary>泛型子类特化（<c>Derived&lt;T&gt;</c>）覆盖父类方法后经父类方法裸调。</summary>
    private const string GenericOverrideCode = """
        class Base {
            func hello() -> string { return "base" }
            func callHello() -> string { return hello() }
            func callThis() -> string { return this.hello() }
        }
        class Derived<T> extends Base {
            func hello() -> string { return "derived" }
        }
        d <- Derived<int>()
        PrintLine(d.hello())
        PrintLine(d.callHello())
        PrintLine(d.callThis())
        """;

    [Fact]
    public void GenericChild_ParentMethodBareCall_DispatchesToOverride_AcrossAllModes()
    {
        AssertAllModes("derived\nderived\nderived\n", GenericOverrideCode);
    }

    /// <summary>未被覆盖时仍走父类实现，覆盖只影响同签名方法。</summary>
    private const string UnoverriddenCode = """
        class A {
            func hello() -> string { return "base" }
            func callHello() -> string { return hello() }
        }
        class Plain<T> extends A {
            func other() -> string { return "plain" }
        }
        PrintLine(A().callHello())
        PrintLine(Plain<int>().callHello())
        PrintLine(Plain<int>().other())
        """;

    [Fact]
    public void UnoverriddenParentMethod_KeepsBaseImplementation_AcrossAllModes()
    {
        AssertAllModes("base\nbase\nplain\n", UnoverriddenCode);
    }

    /// <summary>多级继承：中间层覆盖后，叶子的泛型特化继续覆盖并生效。</summary>
    [Fact]
    public void MultiLevelInheritance_LeafOverrideReachedFromRootMethod_AcrossAllModes()
    {
        const string code = """
            class Root {
                func hello() -> string { return "root" }
                func callHello() -> string { return hello() }
            }
            class Mid extends Root {
                func hello() -> string { return "mid" }
            }
            class Leaf<T> extends Mid {
                func hello() -> string { return "leaf" }
            }
            PrintLine(Root().callHello())
            PrintLine(Mid().callHello())
            PrintLine(Leaf<int>().callHello())
            """;
        AssertAllModes("root\nmid\nleaf\n", code);
    }

    /// <summary>私有方法在泛型特化类内仍可被同类方法裸调。</summary>
    private const string PrivateMethodCode = """
        class Box<T> {
            private func hidden() -> int { return 7 }
            func useHidden() -> int { return hidden() }
        }
        PrintLine(Box<int>().useHidden())
        """;

    [Fact]
    public void GenericClass_PrivateMethodBareCall_StillWorks_AcrossAllModes()
    {
        AssertAllModes("7\n", PrivateMethodCode);
    }

    /// <summary>泛型父类（<c>BaseBox&lt;T&gt;</c>）的方法体内裸调被子类特化覆盖。</summary>
    private const string GenericParentCode = """
        class BaseBox<T> {
            func hello() -> string { return "base" }
            func callHello() -> string { return hello() }
        }
        class JumboBox<T> extends BaseBox<T> {
            func hello() -> string { return "jumbo" }
        }
        PrintLine(JumboBox<int>().callHello())
        """;

    [Fact]
    public void GenericParentMethodBareCall_DispatchesToChildOverride_AcrossAllModes()
    {
        AssertAllModes("jumbo\n", GenericParentCode);
    }
}
