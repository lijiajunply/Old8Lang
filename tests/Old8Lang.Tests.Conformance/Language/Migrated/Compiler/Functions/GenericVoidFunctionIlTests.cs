
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Functions;

/// <summary>
/// 无返回类型注解（或注解为 void）的泛型函数在 IL 模式下的调用点。
/// 回归：类型推断按 <c>void</c> 报特化方法的返回类型，而发射端在 void 调用点补压
/// <c>VoidLangValue</c>，语句丢弃于是漏掉 <c>pop</c>，求值栈残留一个值（IL001）。
/// </summary>
public class GenericVoidFunctionIlTests
{
    private const string Code = """
        // 无返回类型注解的泛型函数：症状用例
        func process<T>(value:T) {
            PrintLine("generic: " + value)
        }

        // 显式注解为 void 的泛型函数
        func announce<T>(value:T) -> void {
            PrintLine("announce: " + value)
        }

        // 多个形参的泛型 void 函数
        func showPair<T>(a:T, b:T) {
            PrintLine("pair: " + a.ToStr() + "," + b.ToStr())
        }

        // 泛型 void 函数调用另一个泛型 void 函数
        func inner<T>(value:T) {
            PrintLine("inner: " + value)
        }

        func outer<T>(value:T) {
            inner(value)
            PrintLine("outer done")
        }

        process(42)
        announce("hi")
        showPair(1, 2)
        outer("x")

        // 调用结果本身仍是语言值：可捕获、可比较 null
        captured <- process(7)
        PrintLine("captured=" + captured.ToStr())
        PrintLine("isNull=" + (captured == null).ToStr())
        """;

    private const string Expected =
        "generic: 42\nannounce: hi\npair: 1,2\ninner: x\nouter done\ngeneric: 7\ncaptured=\nisNull=false\n";

    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static string RunIl(string code)
    {
        return MigratedConformanceBridge.Il(code);
    }

    [Fact]
    public void GenericVoidFunction_CallAsStatement_AllModes()
    {
        Assert.Equal(Expected, MigratedConformanceBridge.Interpreter(Code));
        Assert.Equal(Expected, RunIl(Code));
        Assert.Equal(Expected, MigratedConformanceBridge.Vm(Code));
    }
}
