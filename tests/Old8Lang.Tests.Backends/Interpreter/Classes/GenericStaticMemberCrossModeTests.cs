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
    public void TypeParameterStaticAccess_InStaticMethod_WorksInInterpreterAndIl()
    {
        const string code = """
            class Counter<T> {
                public static count:int <- 0
                public static function bump() -> void {
                    Counter<T>.count <- Counter<T>.count + 1
                }
            }
            Counter<int>.bump()
            Counter<string>.bump()
            Assert.Equal(2, Counter.count)
            """;

        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);

        var ilInterpreter = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)();

        // VM 的泛型静态方法调用（Counter<int>.bump()）尚不可用，单独登记在 changes/Todo.md。
    }
}
