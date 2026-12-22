using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 模块/静态调用桥接：void 结果在 IL 下的语言值表示，以及桥接错误的调用点位置。
/// </summary>
public class ModuleBridgeCallSiteTests
{
    private static Old8Exception RunInterpreterExpectingLanguageError(string code) => Assert.ThrowsAny<Old8Exception>(() => MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code));

    private static Old8Exception RunIlExpectingLanguageError(string code) => Assert.ThrowsAny<Old8Exception>(() => MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code));

    private static Old8Exception RunVmExpectingLanguageError(string code)
    {
        var exception = Assert.ThrowsAny<Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code));

        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is Old8Exception old8Exception)
                return old8Exception;
            if (current is Bytecode.VM.VmException { Value: Old8Exception wrapped })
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

        MigratedConformanceBridge.VerifyAllModes(code);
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
