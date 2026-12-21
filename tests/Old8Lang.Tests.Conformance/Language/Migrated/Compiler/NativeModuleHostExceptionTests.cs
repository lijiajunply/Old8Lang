using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 标准库模块桥接的原生方法在参数非法时，三种后端都必须抛出可被语言 try/catch 捕获的
/// 语言错误（带 ErrorCode），不能把 .NET 异常（ArgumentNullException / FormatException /
/// InvalidOperationException 等）原样泄漏给语言层。
/// </summary>
public class NativeModuleHostExceptionTests
{
    private static void RunAllThreeModes(string code)
    {
        // 1. 解释器模式
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        // 2. IL 编译模式
        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "native_host_exception", ilInterp);
        ilAction();

        // 3. 虚拟机模式
        var vmInterp = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new VM(bytecode).Execute();
    }

    /// <summary>
    /// 生成「调用必须抛指定错误码」的跨模式脚本：未抛异常或错误码不符都会让断言失败。
    /// </summary>
    private static string ExpectCatch(string imports, string call, string expectedErrorCode) => $$"""
        {{imports}}

        caught <- false
        try {
            {{call}}
        } catch (e) {
            caught <- true
            Assert.Equal("{{expectedErrorCode}}", e.ErrorCode)
        }
        Assert.True(caught)
        """;

    [Fact]
    public void OsProcess_EmptyCommand_IsCatchableArgumentError()
        => RunAllThreeModes(ExpectCatch("import OS", "OS.Process(\"\")", "ARGUMENT_ERROR"));

    [Fact]
    public void TimeGetLocalTime_NonStringFormat_IsCatchableArgumentError()
        => RunAllThreeModes(ExpectCatch("import Time", "Time.GetLocalTime(1)", "ARGUMENT_ERROR"));

    [Fact]
    public void TimeGetUtcTime_NonStringFormat_IsCatchableArgumentError()
        => RunAllThreeModes(ExpectCatch("import Time", "Time.GetUtcTime(1)", "ARGUMENT_ERROR"));

    [Fact]
    public void CsvConvertCsvToJson_EmptyContent_IsCatchableArgumentError()
        => RunAllThreeModes(ExpectCatch("import Csv", "Csv.ConvertCsvToJson(\"\")", "ARGUMENT_ERROR"));

    [Fact]
    public void CsvConvertCsvToJsonFile_EmptyFile_IsCatchableRuntimeError()
    {
        var input = Path.Combine(Path.GetTempPath(), $"old8_host_bridge_{Guid.NewGuid():N}.csv");
        var output = Path.Combine(Path.GetTempPath(), $"old8_host_bridge_{Guid.NewGuid():N}.json");
        File.WriteAllText(input, string.Empty);

        try
        {
            var escapedInput = input.Replace('\\', '/');
            var escapedOutput = output.Replace('\\', '/');
            RunAllThreeModes(ExpectCatch("import Csv",
                $"Csv.ConvertCsvToJsonFile(\"{escapedInput}\", \"{escapedOutput}\")", "RUNTIME_ERROR"));
        }
        finally
        {
            if (File.Exists(input)) File.Delete(input);
            if (File.Exists(output)) File.Delete(output);
        }
    }

    [Fact]
    public void TemplateEngineRenderHtml_EmptyTemplate_IsCatchableRuntimeError()
        => RunAllThreeModes(ExpectCatch("import TemplateEngine", "TemplateEngine.RenderHtml(\"\")", "RUNTIME_ERROR"));

    [Fact]
    public void TemplateEngineRenderConfig_EmptyTemplate_IsCatchableRuntimeError()
        => RunAllThreeModes(ExpectCatch("import TemplateEngine", "TemplateEngine.RenderConfig(\"\")", "RUNTIME_ERROR"));

    [Fact]
    public void MachineLearningLoadDataFromCsv_MissingPath_IsCatchableArgumentError()
        => RunAllThreeModes(ExpectCatch("import MachineLearning", "MachineLearning.LoadDataFromCsv()", "ARGUMENT_ERROR"));

    [Fact]
    public void MachineLearningSplitData_MissingData_IsCatchableArgumentError()
        => RunAllThreeModes(ExpectCatch("import MachineLearning", "MachineLearning.SplitData()", "ARGUMENT_ERROR"));

    [Fact]
    public void MachineLearningSplitData_NonDataViewArgument_IsCatchableArgumentError()
        => RunAllThreeModes(ExpectCatch("import MachineLearning", "MachineLearning.SplitData(1)", "ARGUMENT_ERROR"));

    [Fact]
    public void ValidModuleCalls_StillSucceed()
    {
        RunAllThreeModes("""
            import OS
            import Time
            import Csv
            import TemplateEngine
            import MachineLearning

            Assert.Equal("hi", OS.Process("echo hi"))
            Assert.True(Time.GetLocalTime("yyyy").Length() == 4)
            Assert.Equal("[{\"a\":\"1\",\"b\":\"2\"}]", Csv.ConvertCsvToJson("a,b\n1,2"))
            Assert.Equal("hello world", TemplateEngine.RenderHtml("hello world"))
            Assert.Equal("plain", TemplateEngine.RenderConfig("plain"))
            MachineLearning.InitMlContext(1)
            """);
    }
}
