namespace Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;

/// <summary>由真实目录枚举脚本的记录类型；<paramref name="Entries"/> 是须证明无副作用的入口成员。</summary>
internal sealed record ScriptProvider(
    string RecordType,
    IReadOnlyList<string> Entries);

/// <summary>只能在运行期确定的生成参数：以固定样本代替，并写明为何样本足以覆盖。</summary>
internal sealed record GeneratorSample(IReadOnlyList<object> Values, string Reason);

internal sealed record SyntaxExpectation(string TextHash, int Line, int Column, string ErrorCode, string Message);

/// <summary>
/// 静态追踪之外的显式登记。每项都必须在扫描中被命中，否则按过期登记报错。
/// </summary>
internal sealed record ScriptRegistry
{
    public IReadOnlyList<ScriptProvider> Providers { get; init; } = [];

    /// <summary>键为“类型.方法.形参”。</summary>
    public IReadOnlyDictionary<string, GeneratorSample> Samples { get; init; } = new Dictionary<string, GeneratorSample>();

    /// <summary>没有任何调用方的包装方法，键为“类型.方法”。</summary>
    public IReadOnlyDictionary<string, string> UnusedWrappers { get; init; } = new Dictionary<string, string>();

    /// <summary>由其他测试逐文件解析的外部语料读取类型。</summary>
    public IReadOnlyDictionary<string, string> ExternalCorpora { get; init; } = new Dictionary<string, string>();

    /// <summary>目标扩展名由用户决定、内容不是脚本的写文件成员，键为“类型.方法”。</summary>
    public IReadOnlyDictionary<string, string> NonScriptWrites { get; init; } = new Dictionary<string, string>();

    /// <summary>Exact source ID, text hash, SyntaxError code, position and original message.</summary>
    public IReadOnlyDictionary<string, SyntaxExpectation> ExpectedSyntaxErrors { get; init; } =
        new Dictionary<string, SyntaxExpectation>();

    // Never accept a guessed position/message. The intentional error needs a separate real oracle capture.
    public IReadOnlyList<string> PendingSyntaxOracles { get; init; } = [];

    public static ScriptRegistry Repository { get; } = new()
    {
        Providers =
        [
            new("CrossModeScenario",
                ["CrossModeScenarioCatalog.GetCoreScenarios", "Stage4CollectionScenarioCatalog.BuildScenarios",
                    "P2P3ScenarioCatalog.GetScenarios", "Phase5WorkloadRunner.GetRealWorldScenarios"]),
            new("AppScenario", ["ClosureAppBenchmarkRunner.GetScenarios"]),
            new("VmTieringScenario", ["VmTieringScenarioCatalog.All"]),
            new("InterpreterProbeScenario", ["InterpreterSamplingCatalog.All",
                "InterpreterProbeScenarios.CreateInterpreter", "InterpreterProbeScenarios.BindingIsolation",
                "InterpreterSessionScenarios.Accumulator", "InterpreterSessionScenarios.Shadowing",
                "InterpreterSessionScenarios.ExceptionRecovery"])
        ],
        Samples = new Dictionary<string, GeneratorSample>
        {
            ["CompileChurnRunner.BuildDiffLambdaCode.offset"] = new(
                [0, 1, 100, 140],
                "offset 来自迭代序号或 100+r*10，只填入一个非负整数字面量，不改变语法结构。"),
            ["TestDataGenerator.BuildTestScript.generatedAt"] = new(
                ["2026-01-01 00:00:00"],
                "生成时间只写入首部行注释。")
        },
        UnusedWrappers = new Dictionary<string, string>
        {
            ["InterpreterBenchmarkBase.ParseCode"] = "供派生基准使用的受保护辅助方法，目前没有调用方。",
            ["InterpreterStageProbes.RunBuildProbe"] = "供验证测试调用的公开探针入口，基准程序集内无直接调用方。",
            ["InterpreterStageProbes.RunFirstExecutionProbe"] = "供验证测试调用的公开探针入口，基准程序集内无直接调用方。",
            ["ReusedAstProbe.Create"] = "供验证测试调用的公开探针入口，基准程序集内无直接调用方。"
        },
        ExternalCorpora = new Dictionary<string, string>
        {
            ["ParserBenchmarkCorpus.ReadInput"] = "tests/Old8Lang.Tests.Parser/Differential/ParserBenchmarkInputTests.cs",
            ["ParserBenchmarkCorpus.LoadSuccessCorpusCore"] = "tests/Old8Lang.Tests.Parser/Differential/ParserDifferentialTests.cs"
        },
        NonScriptWrites = new Dictionary<string, string>
        {
            ["IlSteadyStateRunner.Run"] = "用户指定路径的 Markdown 报告。"
        },
        ExpectedSyntaxErrors = new Dictionary<string, SyntaxExpectation>
        {
            ["Old8Lang.Benchmarks/Benchmarks/Parser/ParserCoreBenchmark.cs::ParserCoreBenchmark.ParseWithSyntaxErrors#code@Old8Lang.Benchmarks/Benchmarks/Parser/ParserCoreBenchmark.cs:652:20@22687"] =
                new(
                    "79c8adf6ceb8895707b66c115a4f158912db1a7a69de2eb9248b19a4eaa85e9a",
                    6,
                    6,
                    "SYNTAX_ERROR",
                    "语法错误：无法识别的主表达式类型 'Assignment'，值为 '<-'。建议检查表达式结构是否正确。")
        }
    };

}
