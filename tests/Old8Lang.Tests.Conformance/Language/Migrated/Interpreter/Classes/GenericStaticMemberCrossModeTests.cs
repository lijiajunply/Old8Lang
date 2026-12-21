using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Classes;

/// <summary>
/// 泛型类体内用 Counter&lt;T&gt;.count 形式访问静态成员的跨模式测试。
/// 缺陷背景：解释器在静态/实例方法体里把 T 当成未知类型，IL/VM 按类原名共享静态存储。
/// </summary>
public class GenericStaticMemberCrossModeTests
{
    private const string InstanceMethodCode = """
        class Counter<T> {
            public static count:int <- 0
            public func poke() -> void {
                Counter<T>.count <- Counter<T>.count + 1
            }
        }
        c <- Counter<int>()
        c.poke()
        c.poke()
        Assert.Equal(2, Counter.count)
        """;

    private static void RunAllThreeModes(string code)
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);

        var ilInterpreter = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    }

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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "generic_static", interpreter)();
        });

        const string compileBanner = "[编译信息] 编译成功";
        // 编译提示可能带前缀（空行/颜色码），按出现位置截断而不是只认首行。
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

    /// <summary>
    /// Todo 402 的最小复现：静态字段未标注类型时，类体内 <c>Counter&lt;T&gt;.count</c>
    /// 的读写在三模式都走类原名共享静态存储，输出逐行一致（1、2）。
    /// </summary>
    [Fact]
    public void TypeParameterStaticAccess_UntypedField_PrintsSameOutputAcrossModes()
    {
        const string code = """
            class Counter<T> {
                public static count <- 0
                public static func bump() -> int {
                    Counter<T>.count <- Counter<T>.count + 1
                    return Counter<T>.count
                }
            }
            PrintLine(Counter<int>.bump())
            PrintLine(Counter<int>.bump())
            """;

        const string expected = "1\n2\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void TypeParameterStaticAccess_InInstanceMethod_MatchesAcrossModes()
    {
        RunAllThreeModes(InstanceMethodCode);
    }

    [Fact]
    public void TypeParameterStaticAccess_InStaticMethod_MatchesAcrossModes()
    {
        const string code = """
            class Counter<T> {
                public static count:int <- 0
                public static func bump() -> int {
                    Counter<T>.count <- Counter<T>.count + 1
                    return Counter<T>.count
                }
            }
            Assert.Equal(1, Counter<int>.bump())
            Assert.Equal(2, Counter<int>.bump())
            Assert.Equal(3, Counter<string>.bump())
            Assert.Equal(3, Counter.count)
            """;

        RunAllThreeModes(code);
    }

    /// <summary>
    /// 裸类名作静态接收者（<c>Counter.bump()</c>）的裁决：全部类型参数取 object 的
    /// 「默认 object 特化」，与解释器的类原名模板、VM 的默认特化口径一致；
    /// 静态存储与显式特化（<c>Counter&lt;int&gt;</c>）共享同一份外壳字段。
    /// </summary>
    [Fact]
    public void BareClassNameStaticCall_UsesDefaultObjectSpecialization_MatchesAcrossModes()
    {
        const string code = """
            class Counter<T> {
                public static count <- 0
                public static func bump() -> int {
                    Counter<T>.count <- Counter<T>.count + 1
                    return Counter<T>.count
                }
            }

            // 连续两次裸类名调用：与 Counter<object>.bump() 等价，返回 1、2
            Assert.Equal(1, Counter.bump())
            Assert.Equal(2, Counter.bump())
            Assert.Equal(2, Counter.count)

            // 与显式特化共享静态存储：int 特化接着计数并读到 3
            Assert.Equal(2, Counter<int>.count)
            Assert.Equal(3, Counter<int>.bump())
            Assert.Equal(3, Counter.count)

            // 两种形态的静态字段读写保持一致：裸类名写入对显式特化可见
            Counter.count <- 10
            Assert.Equal(10, Counter<int>.count)
            Assert.Equal(11, Counter<int>.bump())
            Assert.Equal(11, Counter.count)
            """;

        RunAllThreeModes(code);
    }

    /// <summary>
    /// Todo 1980：静态方法形参注解就是类型参数 <c>T</c> 时，裸类名调用按默认 object 特化，
    /// 显式类型实参调用按实际特化绑定 <c>T</c>；三模式输出一致。
    /// </summary>
    [Fact]
    public void GenericStaticMethodWithTypeParameterParameter_MatchesAcrossModes()
    {
        const string code = """
            class Box<T> {
                public static func put(v:T) -> object {
                    return v
                }
            }
            PrintLine(Box.put(5))
            PrintLine(Box<int>.put(7))
            PrintLine(Box<string>.put("x"))
            """;

        const string expected = "5\n7\nx\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    /// <summary>
    /// 类型参数同时出现在返回注解时，特化后的返回类型同样生效；裸类名走 object 特化。
    /// </summary>
    [Fact]
    public void GenericStaticMethodWithTypeParameterReturn_MatchesAcrossModes()
    {
        const string code = """
            class Box<T> {
                public static func id(v:T) -> T {
                    return v
                }
            }
            PrintLine(Box<int>.id(3))
            PrintLine(Box.id("s"))
            """;

        const string expected = "3\ns\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    /// <summary>
    /// 约束不接受 object 时，裸类名调用在三种模式都报可读错误并要求写显式类型实参；
    /// 显式 <c>Num&lt;int&gt;</c> 调用照常可用。
    /// </summary>
    [Fact]
    public void BareStaticCall_ConstraintRejectingObject_ThrowsReadableErrorInAllModes()
    {
        const string bareCallCode = """
            class Num<T> where T : struct {
                public static func bump() -> int {
                    return 1
                }
            }
            PrintLine(Num.bump())
            """;

        var interpreter = new LangInterpreter();
        var interpreterError = Assert.ThrowsAny<Exception>(() =>
            interpreter.Build(bareCallCode).Run(interpreter.Manager));
        Assert.Contains("默认 object 特化", interpreterError.Message);
        Assert.Contains("Num<int>", interpreterError.Message);

        var ilError = Assert.ThrowsAny<Exception>(() =>
        {
            var ilInterpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(
                ilInterpreter.Build(bareCallCode), "constraint_bare", ilInterpreter)();
        });
        Assert.Contains("默认 object 特化", ilError.Message);
        Assert.Contains("Num<int>", ilError.Message);

        var vmError = Assert.ThrowsAny<Exception>(() =>
        {
            var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(bareCallCode));
            new VM(bytecode).Execute();
        });
        Assert.Contains("默认 object 特化", vmError.Message);
        Assert.Contains("Num<int>", vmError.Message);

        const string explicitCallCode = """
            class Num<T> where T : struct {
                public static func bump() -> int {
                    return 1
                }
            }
            PrintLine(Num<int>.bump())
            """;
        Assert.Equal("1\n", RunInterpreter(explicitCallCode));
        Assert.Equal("1\n", RunIl(explicitCallCode));
        Assert.Equal("1\n", RunVm(explicitCallCode));
    }
}
