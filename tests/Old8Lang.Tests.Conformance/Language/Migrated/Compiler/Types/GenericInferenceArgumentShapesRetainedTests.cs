using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Types;

/// <summary>
/// 解释器泛型类型推断覆盖容器实参与表达式实参（Todo 1637）。
/// </summary>
/// <remarks>
/// 传入列表/字典/元组值与 <c>intVal + 2</c> 这类表达式时，解释器原先只认得
/// int/double/string/bool/char 与类实例，推断失败后报「无法推断泛型函数」。
/// 现在按运行时容器类型名与操作数已知类型做静态推断（不执行实参表达式）。
///
/// VM 的调用点推断只认编译期注解：未注解变量、容器字面量与运算表达式仍在
/// <c>changes/Todo.md</c>「VM 无法从变量实参推断泛型类型参数」条目下待办，
/// 因此这些形态只收敛解释器与 IL；带注解的容器实参三模式一致。
/// </remarks>
public class GenericInferenceArgumentShapesRetainedTests
{
    private const string AnnotatedContainerCode = """
        func identity<T>(value:T) -> T {
            return value
        }

        nums:array<int> <- [1, 2, 3]
        PrintLine(identity(nums))

        scores:dict<string, int> <- {"a": 1, "b": 2}
        PrintLine(identity(scores))

        """;

    private const string AnnotatedContainerExpected = "[1, 2, 3]\n{\"a\": 1, \"b\": 2}\n";

    private const string InferredArgumentCode = """
        func identity<T>(value:T) -> T {
            return value
        }

        listVal <- [1, 2, 3]
        PrintLine(identity(listVal))

        dictVal <- {"a": 1, "b": 2}
        PrintLine(identity(dictVal))

        intVal <- 5
        PrintLine(identity(intVal + 2))

        PrintLine(identity([7, 8]))
        PrintLine(identity("x" + "y"))
        PrintLine(identity(2 * 3))

        """;

    private const string InferredArgumentExpected = "[1, 2, 3]\n{\"a\": 1, \"b\": 2}\n7\n[7, 8]\nxy\n6\n";

    private const string UninferableCode = """
        func identity<T>(value:T) -> T {
            return value
        }

        func add(a:int, b:int) -> int {
            return a + b
        }

        identity(add)
        PrintLine(add(2, 3))

        """;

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
        var ilInterp = new LangInterpreter();
        var ilStdout = Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)());
        return string.Join('\n', ilStdout.Split('\n')
            .Where(line => !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));
    }

    private static string RunVm(string code)
    {
        var vmInterp = new LangInterpreter();
        return Capture(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(new BytecodeCompiler().Compile(vmInterp.Build(code))).Execute());
    }

    [Fact]
    public void AnnotatedContainerArguments_AllModes()
    {
        var interp = new LangInterpreter();
        Assert.Equal(AnnotatedContainerExpected, Capture(() => interp.Build(AnnotatedContainerCode).Run(interp.Manager)));

        Assert.Equal(AnnotatedContainerExpected, RunIl(AnnotatedContainerCode));
        Assert.Equal(AnnotatedContainerExpected, RunVm(AnnotatedContainerCode));
    }

    [Fact]
    public void InferredContainerAndExpressionArguments_InterpreterAndIl()
    {
        var interp = new LangInterpreter();
        Assert.Equal(InferredArgumentExpected,
            Capture(() => interp.Build(InferredArgumentCode).Run(interp.Manager)));

        Assert.Equal(InferredArgumentExpected, RunIl(InferredArgumentCode));
    }

    [Fact]
    public void UninferableFunctionArgument_InterpreterRequiresExplicitTypeArguments()
    {
        var interp = new LangInterpreter();
        var interpreterError = Assert.Throws<InvalidOperationError>(() =>
            Capture(() => interp.Build(UninferableCode).Run(interp.Manager)));
        Assert.Contains("无法推断泛型函数 'identity'", interpreterError.Message);

        // IL 按 CLR 委托类型推断、VM 以动态占位特化，两者都能执行；
        // 解释器要求显式类型实参，属既有跨模式差异（已记 changes/Todo.md）。
        Assert.Equal("5\n", RunIl(UninferableCode));
        Assert.Equal("5\n", RunVm(UninferableCode));
    }
}
