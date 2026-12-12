using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Interpreter.Classes;

/// <summary>
/// 泛型类体内用 Counter&lt;T&gt;.count 形式访问静态成员的跨模式测试。
/// 缺陷背景：解释器在静态/实例方法体里把 T 当成未知类型，IL/VM 按类原名共享静态存储。
/// </summary>
public class GenericStaticMemberCrossModeTests
{
    private const string InstanceMethodCode = """
        class Counter<T> {
            public static count:int <- 0
            public function poke() -> void {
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
}
