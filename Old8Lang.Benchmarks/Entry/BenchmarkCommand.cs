namespace Old8Lang.Benchmarks.Entry;

/// <summary>
/// Benchmark 项目支持的命令类型。
/// </summary>
public enum BenchmarkCommand
{
    DefaultParserBenchmark,
    Validate,
    VmDiagnose,
    QuickCompare,
    Vm,
    VmReport,
    VmExtended,
    VmReportExtended,
    VmQuick,
    VmReportQuick,
    VmNightly,
    VmReportNightly,
    VmConcurrency,
    VmReportConcurrency,
    CrossMode,
    CrossModeReport,
    P2P3Report,
    VmObjectDiagnose,
    Phase5Suite,
    CompileChurn,
    ClosureApp,
    VmTiering,
    InterpreterReport
}
