using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Generics;

/// <summary>
/// 虚拟机泛型调用「变量实参」推断测试（Todo 1595）
/// 变量实参在编译期没有静态类型，虚拟机退回动态占位特化 <c>f$any</c>，
/// 运行期按实参实际值执行；这里同时对照解释器（-f）的结果，保证两端语义一致。
/// </summary>
public class VMGenericImplicitVariableArgumentTests
{
    private const string IdentityCode = """
        func identity<T>(x:T):T {
            return x
        }
        """;
    private static readonly int[] expectedItems = [ 1, 2, 3 ];

    [Fact]
    public void GenericFunction_VariableIntArgument_InfersFromRuntimeValue()
    {
        var code = IdentityCode + """

            intVal <- 5
            result <- identity(intVal)
            """;

        Assert.Equal(5, RunInVm(code, "result"));
        Assert.Equal(5, Assert.IsType<IntLangValue>(RunInInterpreter(code, "result")).Value);
    }

    [Fact]
    public void GenericFunction_VariableStringArgument_InfersFromRuntimeValue()
    {
        var code = IdentityCode + """

            textVal <- "hello"
            result <- identity(textVal)
            """;

        Assert.Equal("hello", RunInVm(code, "result"));
        Assert.Equal("hello", Assert.IsType<StringLangValue>(RunInInterpreter(code, "result")).Value);
    }

    [Fact]
    public void GenericFunction_VariableListArgument_InfersFromRuntimeValue()
    {
        var code = IdentityCode + """

            listVal <- [1, 2, 3]
            result <- identity(listVal)
            """;

        var vmResult = RunInVm(code, "result");
        var items = Assert.IsAssignableFrom<System.Collections.IEnumerable>(vmResult)
            .Cast<object?>()
            .Select(Convert.ToInt32)
            .ToList();
        Assert.Equal(expectedItems, items);

        // 解释器（-f）的 GenericTypeInference 只认基础字面量与类实例，列表实参目前会报
        // 「无法推断泛型函数」；这里按 IL 模式的既有结果对齐运行期语义（已记入 changes/Todo.md）。
    }

    [Fact]
    public void GenericFunction_SameFunctionMultipleRuntimeTypes_KeepsResultsSeparate()
    {
        var code = IdentityCode + """

            intVal <- 5
            textVal <- "hello"
            otherInt <- 7
            otherText <- "hello!"
            first <- identity(intVal)
            second <- identity(textVal)
            third <- identity(otherInt)
            fourth <- identity(otherText)
            """;

        Assert.Equal(5, RunInVm(code, "first"));
        Assert.Equal("hello", RunInVm(code, "second"));
        Assert.Equal(7, RunInVm(code, "third"));
        Assert.Equal("hello!", RunInVm(code, "fourth"));

        Assert.Equal(5, Assert.IsType<IntLangValue>(RunInInterpreter(code, "first")).Value);
        Assert.Equal("hello", Assert.IsType<StringLangValue>(RunInInterpreter(code, "second")).Value);
        Assert.Equal(7, Assert.IsType<IntLangValue>(RunInInterpreter(code, "third")).Value);
        Assert.Equal("hello!", Assert.IsType<StringLangValue>(RunInInterpreter(code, "fourth")).Value);
    }

    [Fact]
    public void GenericFunction_ExplicitTypeArgumentWithVariable_NotRegressed()
    {
        var code = IdentityCode + """

            intVal <- 5
            result <- identity<int>(intVal)
            """;

        Assert.Equal(5, RunInVm(code, "result"));
        Assert.Equal(5, Assert.IsType<IntLangValue>(RunInInterpreter(code, "result")).Value);
    }

    private static object? RunInVm(string code, string variableName)
    {
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();
        return vm.GetGlobalVariable(variableName);
    }

    private static LangValueType? RunInInterpreter(string code, string variableName)
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
        return interpreter.Manager.GetValue(new LangId(variableName));
    }
}
