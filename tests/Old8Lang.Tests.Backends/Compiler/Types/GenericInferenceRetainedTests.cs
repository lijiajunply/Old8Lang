using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Types;

/// <summary>
/// 泛型函数隐式类型实参的递归、转发与嵌套推断保留：IL 对复用特化会向 stdout 打印
/// [DEBUG] Reusing existing specialization（见 changes/Todo.md），无法收敛为共享 stdout。
/// </summary>
[Collection("Sequential")]
public class GenericInferenceRetainedTests
{
    private const string Code = """
        func identity<T>(value:T) -> T {
            return value
        }

        func second<T>(a:T, b:T) -> T {
            return b
        }

        func countDown<T>(a:T, b:T) -> T {
            if a <= 0 {
                return b
            }
            return countDown(a - 1, b)
        }

        func wrap<T>(value:T) -> T {
            return value
        }

        func produce() -> string {
            return "ok"
        }

        func caller() -> string {
            return identity(produce())
        }

        func identityExplicit<T>(value:T) -> T {
            return value
        }

        func relay<T>(value:T) -> T {
            return identityExplicit<T>(value)
        }

        func makePair<K, V>(key:K, value:V) -> string {
            return key.ToStr() + "," + value.ToStr()
        }

        func getFirst<T>(arr:object) -> T {
            return arr[0]
        }

        x:int <- 42

        func fromParameter(v:double) -> double {
            return identity(v)
        }

        func fromLocal() -> string {
            s:string <- "hi"
            return identity(s)
        }

        PrintLine(second(1, 2.5))
        PrintLine(identity(x))
        PrintLine(fromParameter(1.5))
        PrintLine(fromLocal())
        PrintLine(identity(produce()))
        PrintLine(caller())
        PrintLine(countDown(3, 7))
        PrintLine(wrap(identity(42)))
        PrintLine(wrap(identity("hi")))
        PrintLine(relay(5))
        PrintLine(relay("hi"))
        PrintLine(makePair<string, int>("age", 25))
        numbers <- [10, 20, 30]
        PrintLine(getFirst<int>(numbers))
        PrintLine(identity<int>(100))
        PrintLine(identity<string>("test"))
        PrintLine(identity<double>(2.5))
        PrintLine(identity<bool>(true))

        """;

    private const string Expected = "2.5\n42\n1.5\nhi\nok\nok\n7\n42\nhi\n5\nhi\nage,25\n10\n100\ntest\n2.5\ntrue\n";

    private static string Capture(Action action)
    {
        var original = Console.Out;
        var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            Console.SetOut(original);
        }

        return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
    }

    [Fact]
    public void ImplicitTypeArguments_RecursiveAndForwardingTiers_AllModes()
    {
        var interp = new LangInterpreter();
        Assert.Equal(Expected, Capture(() => interp.Build(Code).Run(interp.Manager)));

        var ilInterp = new LangInterpreter();
        var ilStdout = Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(Code), "test", ilInterp)());
        var filtered = string.Join('\n', ilStdout.Split('\n').Where(line =>
            !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));
        Assert.Equal(Expected, filtered);

        var vmInterp = new LangInterpreter();
        Assert.Equal(Expected, Capture(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(new BytecodeCompiler().Compile(vmInterp.Build(Code))).Execute()));
    }
}
