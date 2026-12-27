using Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;

namespace Old8Lang.Benchmarks.Benchmarks.Interpreter.Sampling;

/// <summary>采样阶段的完整场景目录（S0–S5），汇总与子进程调度均以此为准。</summary>
public sealed record InterpreterSamplingScenario(
    string Stage,
    string Scenario,
    string Category,
    InterpreterProbeScenario Probe,
    string OperationUnit);

public static class InterpreterSamplingCatalog
{
    public const string SchemaVersion = "1";
    public const string S0ScenarioName = "PrintLine_42";
    public const int DefaultProcessCount = 5;
    public const int DefaultS0LaunchCount = 15;

    /// <summary>S0 真实一行脚本；结果变量读标准输出，期望逐行匹配 "42"。</summary>
    public static InterpreterProbeScenario S0Probe { get; } = new(
        Name: S0ScenarioName,
        SourceCode: "PrintLine(42)",
        ResultVariable: "stdout",
        ExpectedResult: "42",
        Operations: 1,
        ExpectedOutput: "42\n");

    public static IReadOnlyList<InterpreterSamplingScenario> All { get; } = BuildAll();

    public static InterpreterProbeScenario? FindProbe(string stage, string scenario) =>
        All.FirstOrDefault(item => item.Stage == stage && item.Scenario == scenario)?.Probe;

    public static int StageOrder(string stage) => stage switch
    {
        "S0" => 0,
        "S1" => 1,
        "S2" => 2,
        "S3" => 3,
        "S4" => 4,
        "S5" => 5,
        _ => int.MaxValue
    };

    public static string ReportedUnit(string stage) => stage switch
    {
        "S0" => "ms/process",
        "S1" => "us/instance",
        "S2" => "ms/source",
        "S3" => "ms/run-total",
        "S4" => "ms/run-total",
        "S5" => "ms/session-total",
        _ => "ms"
    };

    public static double ReportedValue(string stage, double milliseconds) =>
        stage == "S1" ? milliseconds * 1000 : milliseconds;

    private static List<InterpreterSamplingScenario> BuildAll()
    {
        var scenarios = new List<InterpreterSamplingScenario>
        {
            new("S0", S0ScenarioName, "Process", S0Probe, "launch"),
            new("S1", InterpreterProbeScenarios.CreateInterpreter.Name, "Create",
                InterpreterProbeScenarios.CreateInterpreter, "instance")
        };

        foreach (var crossMode in CrossMode.CrossModeScenarioCatalog.GetCoreScenarios())
        {
            var probe = InterpreterProbeScenarios.FromCrossMode(crossMode);
            scenarios.Add(new("S2", probe.Name, crossMode.Category, probe, "source"));
            scenarios.Add(new("S3", probe.Name, crossMode.Category, probe, "run"));
            scenarios.Add(new("S4", probe.Name, crossMode.Category, probe, "reused-ast-run"));
        }

        foreach (var session in new[]
                 {
                     InterpreterSessionScenarios.Accumulator,
                     InterpreterSessionScenarios.Shadowing,
                     InterpreterSessionScenarios.ExceptionRecovery
                 })
        {
            scenarios.Add(new("S5", session.Name, "Session", session, "session"));
        }

        return scenarios;
    }
}

/// <summary>每个采样进程独立写出的明细文件；无分配数据时必须为 null。</summary>
public sealed record InterpreterProcessCapture(
    string SchemaVersion,
    string Stage,
    string Scenario,
    string SourceId,
    int ProcessIndex,
    int ProcessId,
    string Label,
    int Warmup,
    int Rounds,
    int Batch,
    double EmptyTimerOverheadMs,
    bool ResolutionSufficient,
    bool AllocationSupported,
    string Clock,
    string Framework,
    string OsDescription,
    string ProcessArchitecture,
    int ProcessorCount,
    string? Error,
    IReadOnlyList<InterpreterSample> Samples);

public sealed record InterpreterExpectedGroup(
    string Stage,
    string Scenario,
    string SourceId,
    int ProcessCount,
    int Rounds,
    int Warmup);

public sealed record InterpreterReportEnvironment(
    DateTime GeneratedAtUtc,
    string GitCommit,
    string GitStatusShort,
    string Configuration,
    string OsDescription,
    string OsArchitecture,
    string ProcessArchitecture,
    int ProcessorCount,
    string FrameworkDescription,
    string RuntimeVersion,
    string CommandLine);

public sealed record InterpreterReportParameters(
    int Warmup,
    int Rounds,
    int ProcessCount,
    int S0LaunchCount,
    string? Filter,
    string Label,
    int? LockedBatch = null);

public sealed record InterpreterScenarioSummary(
    string Stage,
    string Scenario,
    string SourceId,
    string Category,
    long Operations,
    string OperationUnit,
    int ProcessCount,
    int SampleCount,
    int Batch,
    IReadOnlyList<double> ProcessMediansMs,
    double MedianMs,
    double MadMs,
    string ReportedUnit,
    double ReportedMedian,
    double ReportedMad,
    double MedianPerOperationMs,
    double MadPerOperationMs,
    IReadOnlyList<double?> ProcessMedianAllocatedBytes,
    double? MedianAllocatedBytes,
    double? MedianAllocatedBytesPerOperation,
    double MedianEmptyTimerOverheadMs,
    bool AllocationSupported,
    bool ResolutionSufficient);

public sealed record InterpreterSamplingReport(
    string SchemaVersion,
    string Label,
    DateTime GeneratedAtUtc,
    InterpreterReportEnvironment Environment,
    InterpreterReportParameters Parameters,
    IReadOnlyList<string> RawFiles,
    IReadOnlyList<InterpreterScenarioSummary> Summaries,
    IReadOnlyList<InterpreterSample> Samples);

public sealed record InterpreterAggregationResult(
    bool IsValid,
    InterpreterSamplingReport? Report,
    IReadOnlyList<string> Errors);

public sealed record InterpreterScenarioComparison(
    string Stage,
    string Scenario,
    bool IsComparable,
    bool IsUnstable,
    double? MedianDifferencePercent,
    double BaselineNoiseRatio,
    double CandidateNoiseRatio,
    IReadOnlyList<string> Reasons);

public sealed record InterpreterReportComparison(
    bool IsComparable,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<InterpreterScenarioComparison> Scenarios);
