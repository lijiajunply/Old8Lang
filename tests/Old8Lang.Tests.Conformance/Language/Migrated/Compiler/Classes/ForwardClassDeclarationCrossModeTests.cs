using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 批次 47 回归：父类声明写在本类之后（前向类声明）。
/// <list type="bullet">
/// <item>类声明按源码顺序编译时，子类先于父类出现也要解析出完整父链，父类字段/方法对子类可见。</item>
/// <item>普通父类、泛型父类与三层链的前向声明的结果与解释器一致。</item>
/// <item>互相继承（A extends B、B extends A）在 IL 给出可捕获的 TYPE_ERROR，不递归导致栈溢出。</item>
/// </list>
/// </summary>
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "forward_class", interpreter)();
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

    private const string ChildRedeclaresFieldCode = """
        class IntBox extends Box {
            val: int <- 7
            func get() -> int {
                return val
            }
        }
        class Box {
            val: int <- 1
        }
        b <- IntBox()
        PrintLine(b.get())
        PrintLine(b.val)
        """;

    [Fact]
    public void NonGenericParentDeclaredAfterChild_AcrossAllModes()
    {
        const string expected = "7\n7\n";
        Assert.Equal(expected, RunInterpreter(ChildRedeclaresFieldCode));
        Assert.Equal(expected, RunIl(ChildRedeclaresFieldCode));
        Assert.Equal(expected, RunVm(ChildRedeclaresFieldCode));
    }

    private const string InheritedFieldAndMethodCode = """
        class IntBox extends Box {
            func get() -> int {
                return val
            }
        }
        class Box {
            val: int <- 1
            func tag() -> string {
                return "box"
            }
        }
        b <- IntBox()
        PrintLine(b.get())
        PrintLine(b.val)
        PrintLine(b.tag())
        """;

    [Fact]
    public void ChildBeforeParent_InheritedFieldAndMethodAvailable_AcrossAllModes()
    {
        // 子类方法体里的裸字段名 val 与父类方法 tag() 都必须沿父链解析；
        // 父链丢失时 IL 报「变量 'val' 未声明」。
        const string expected = "1\n1\nbox\n";
        Assert.Equal(expected, RunInterpreter(InheritedFieldAndMethodCode));
        Assert.Equal(expected, RunIl(InheritedFieldAndMethodCode));
        Assert.Equal(expected, RunVm(InheritedFieldAndMethodCode));
    }

    private const string GenericParentDeclaredAfterChildCode = """
        class Holder<T> extends Box {
            other: T <- 5
            func fromParent() -> string {
                return tag() + ":" + val.ToStr()
            }
        }
        class Box {
            val: int <- 1
            func tag() -> string {
                return "box"
            }
        }
        h <- Holder<int>()
        PrintLine(h.val)
        PrintLine(h.other)
        PrintLine(h.fromParent())
        """;

    [Fact]
    public void GenericChildWithForwardNonGenericParent_AcrossAllModes()
    {
        const string expected = "1\n5\nbox:1\n";
        Assert.Equal(expected, RunInterpreter(GenericParentDeclaredAfterChildCode));
        Assert.Equal(expected, RunIl(GenericParentDeclaredAfterChildCode));
        Assert.Equal(expected, RunVm(GenericParentDeclaredAfterChildCode));
    }

    private const string ThreeLevelChainCode = """
        class Leaf extends Mid {
            leaf: string <- "L"
            func show() -> string {
                return root + "/" + mid + "/" + leaf
            }
        }
        class Mid extends Root {
            mid: string <- "M"
        }
        class Root {
            root: string <- "R"
            func tag() -> string {
                return "root:" + root
            }
        }
        l <- Leaf()
        PrintLine(l.show())
        PrintLine(l.tag())
        PrintLine(l.root)
        """;

    [Fact]
    public void ThreeLevelForwardChain_AcrossAllModes()
    {
        const string expected = "R/M/L\nroot:R\nR\n";
        Assert.Equal(expected, RunInterpreter(ThreeLevelChainCode));
        Assert.Equal(expected, RunIl(ThreeLevelChainCode));
        Assert.Equal(expected, RunVm(ThreeLevelChainCode));
    }

    private const string MutualInheritanceCode = """
        class A extends B {
            func a() -> int {
                return 1
            }
        }
        class B extends A {
            func b() -> int {
                return 2
            }
        }
        PrintLine(A().a())
        """;

    [Fact]
    public void MutualInheritance_IlReportsCatchableLanguageError()
    {
        // 前向物化父类不能沿 A→B→A 无限递归：IL 报可捕获的 TYPE_ERROR。
        // 解释器侧对同一段代码仍会栈溢出（与本次 IL 修复无关的既有缺口）。
        var error = Assert.ThrowsAny<TypeError>(() => RunIl(MutualInheritanceCode));
        Assert.Contains("循环继承", error.Message);
    }
}
