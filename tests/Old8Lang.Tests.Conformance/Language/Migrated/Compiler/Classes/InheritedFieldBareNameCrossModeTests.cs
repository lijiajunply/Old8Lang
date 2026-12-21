using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 批次 43 回归：类方法体内的裸名字段读写沿父类链解析。
/// VM 的 <c>BytecodeCompiler.IsClassField</c> 曾只看本类字段，父类声明的实例字段
/// 在编译期被当成未定义名称（<c>NAME_ERROR</c>）；运行期 <c>GetField</c>/<c>SetField</c>
/// 本身能沿 <c>BaseClassName</c> 找到字段。这里按三模式对齐读、写与多级继承。
/// </summary>
public class InheritedFieldBareNameCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "inherited_field_bare", interpreter)();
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

    private const string BareReadCode = """
        class A {
            x:int <- 5
        }
        class B extends A {
            func readX() -> int { return x }
        }
        PrintLine(B().readX())
        """;

    [Fact]
    public void BareReadOfParentField_AcrossAllModes()
    {
        Assert.Equal("5\n", RunInterpreter(BareReadCode));
        Assert.Equal("5\n", RunIl(BareReadCode));
        Assert.Equal("5\n", RunVm(BareReadCode));
    }

    private const string BareWriteCode = """
        class A {
            x:int <- 5
        }
        class B extends A {
            func readX() -> int { return x }
            func bump() -> int {
                x <- x + 1
                return x
            }
        }
        b <- B()
        PrintLine(b.readX())
        PrintLine(b.bump())
        PrintLine(b.readX())
        """;

    [Fact]
    public void BareWriteOfParentField_PersistsAcrossCalls_AcrossAllModes()
    {
        const string expected = "5\n6\n6\n";
        Assert.Equal(expected, RunInterpreter(BareWriteCode));
        Assert.Equal(expected, RunIl(BareWriteCode));
        Assert.Equal(expected, RunVm(BareWriteCode));
    }

    private const string MultiLevelCode = """
        class A { a:int <- 1 }
        class B extends A { b:int <- 2 }
        class C extends B {
            func sum() -> int { return a + b }
            func bumpA() -> int {
                a <- a + 10
                return a + b
            }
        }
        c <- C()
        PrintLine(c.sum())
        PrintLine(c.bumpA())
        PrintLine(c.sum())
        """;

    [Fact]
    public void BareFieldFromGrandparent_ReadsAndWrites_AcrossAllModes()
    {
        const string expected = "3\n13\n13\n";
        Assert.Equal(expected, RunInterpreter(MultiLevelCode));
        Assert.Equal(expected, RunIl(MultiLevelCode));
        Assert.Equal(expected, RunVm(MultiLevelCode));
    }

    private const string GenericParentCode = """
        class Base<T> {
            v
        }
        class Child<T> extends Base<T> {
            init(x:T) { v <- x }
            func read() -> int { return v }
        }
        c <- Child<int>(4)
        PrintLine(c.read())
        """;

    [Fact]
    public void BareFieldOfGenericParent_ReadsAndWrites_AcrossAllModes()
    {
        Assert.Equal("4\n", RunInterpreter(GenericParentCode));
        Assert.Equal("4\n", RunIl(GenericParentCode));
        Assert.Equal("4\n", RunVm(GenericParentCode));
    }
}
