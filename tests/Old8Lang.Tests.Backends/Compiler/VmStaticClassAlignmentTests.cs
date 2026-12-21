using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler;

/// <summary>
/// VM 专有对齐回归：静态类命名实参与裸类值（无跨模式共享契约）。
/// </summary>
public class VmStaticClassAlignmentTests
{
    [Fact]
    public void VmStaticClass_NamedArgsAndBareClassValue_WorkInVm()
    {
        const string code = """
            Assert.Equal(actual: 42, expected: 42)
            Assert.True(condition: true, message: "ok")
            t <- Task
            task <- t.FromResult(99)
            Assert.Equal(99, await task)
            a <- Assert
            a.Equal(expected: "hi", actual: "hi")
            """;

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        vm.Execute();
    }
}
