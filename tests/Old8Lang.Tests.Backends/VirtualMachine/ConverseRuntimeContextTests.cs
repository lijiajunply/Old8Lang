using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.VM;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.Contracts;
using Vm = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine;

/// <summary>
/// VariateManager 与 IRuntimeContext 两种重载必须分派到同一类型转换实现，
/// 包括三个 VM 生成器值的 TypeError 口径。
/// </summary>
public class ConverseRuntimeContextTests
{
    [Fact]
    public void Converse_DispatchesBothOverloadsToSameCoreForScalarsAndVmGenerators()
    {
        var file = new BytecodeFile { EntryPointIndex = 0 };
        file.Functions.Add(new FunctionMetadata
        {
            Name = "<main>",
            Instructions = [new Instruction(OpCode.LoadNull), new Instruction(OpCode.Return)]
        });
        var vm = new Vm(file, standardLibraries: StandardLibraryCatalog.Empty);
        var manager = new VariateManager();
        var target = new TypeLangValue("String");

        var scalar = IntLangValue.Create(1);
        Assert.Equal(scalar.Converse(target, manager).ToDisplayString(),
            scalar.Converse(target, (IRuntimeContext)manager).ToDisplayString());

        LangValueType[] generators =
        [
            new BytecodeGeneratorLangValue(1, vm),
            new BytecodeAsyncGeneratorLangValue(2, vm),
            new BytecodeAsyncStreamLangValue(3, vm)
        ];
        foreach (var value in generators)
        {
            var managerError = Capture(() => value.Converse(target, manager));
            var contextError = Capture(() => value.Converse(target, (IRuntimeContext)manager));
            var managerTypeError = Assert.IsType<TypeError>(managerError);
            var contextTypeError = Assert.IsType<TypeError>(contextError);
            Assert.Contains("不支持类型转换", managerTypeError.Message);
            Assert.Contains("不支持类型转换", contextTypeError.Message);
        }
    }

    private static Exception? Capture(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Old8Exception error)
        {
            return error;
        }
    }
}
