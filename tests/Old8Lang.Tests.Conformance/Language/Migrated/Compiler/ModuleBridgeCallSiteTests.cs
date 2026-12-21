using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 模块/静态调用桥接：void 结果在 IL 下的语言值表示，以及桥接错误的调用点位置。
/// </summary>
public class ModuleBridgeCallSiteTests
{
    private static Old8Exception RunInterpreterExpectingLanguageError(string code)
    {
        var interpreter = new LangInterpreter();
        return Assert.ThrowsAny<Old8Exception>(() => interpreter.Build(code).Run(interpreter.Manager));
    }

    private static Old8Exception RunIlExpectingLanguageError(string code)
    {
        var interpreter = new LangInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "module_bridge_position", interpreter);
        return Assert.ThrowsAny<Old8Exception>(() => action());
    }

    private static Old8Exception RunVmExpectingLanguageError(string code)
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        var exception = Assert.ThrowsAny<Exception>(() => new VM(bytecode).Execute());

        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is Old8Exception old8Exception)
                return old8Exception;
            if (current is Old8Lang.Bytecode.VM.VmException { Value: Old8Exception wrapped })
                return wrapped;
        }

        throw new Xunit.Sdk.XunitException($"期望语言级错误，实际为 {exception.GetType().Name}: {exception.Message}");
    }

    [Fact]
    public void ModuleVoidCallResult_IsVoidValueAcrossModes()
    {
        const string code = """
            import MachineLearning
            x <- MachineLearning.InitMlContext(1)
            Assert.Equal("", x.ToStr())
            """;

        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);

        var ilInterpreter = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "module_void_result", ilInterpreter)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public void ModuleBridgeArgumentError_ReportsCallSitePosition(string mode)
    {
        // 第 2 行第 1 列（列号 0 起始）是调用点：OS.Process() 缺少必需实参。
        const string code = """
            import OS
            OS.Process()
            """;

        var error = mode switch
        {
            "-f" => RunInterpreterExpectingLanguageError(code),
            "-il" => RunIlExpectingLanguageError(code),
            _ => RunVmExpectingLanguageError(code)
        };

        Assert.Equal("ARGUMENT_ERROR", error.ErrorCode);
        Assert.Equal(2, error.Position.Line);
        Assert.Equal(0, error.Position.Column);
    }
}
