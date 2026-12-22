using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 模块/静态调用桥接：void 结果在 IL 下的语言值表示，以及桥接错误的调用点位置。
/// </summary>
public class ModuleBridgeCallSiteTests
{
    private static Old8Exception RunInterpreterExpectingLanguageError(string code) => Assert.ThrowsAny<Old8Exception>(() => MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code));

    private static Old8Exception RunIlExpectingLanguageError(string code) => Assert.ThrowsAny<Old8Exception>(() => MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code));

    private static Old8Exception RunVmExpectingLanguageError(string code) =>
        MigratedConformanceBridge.AssertThrowsUnwrapped<ArgumentError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code));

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
