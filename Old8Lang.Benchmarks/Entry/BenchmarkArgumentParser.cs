namespace Old8Lang.Benchmarks.Entry;

/// <summary>
/// 命令行参数解析器。
/// </summary>
internal static class BenchmarkArgumentParser
{
    private static readonly Dictionary<string, BenchmarkCommand> Commands = new(StringComparer.Ordinal)
    {
        ["--validate"] = BenchmarkCommand.Validate,
        ["--vm-diagnose"] = BenchmarkCommand.VmDiagnose,
        ["--quick"] = BenchmarkCommand.QuickCompare,
        ["--vm"] = BenchmarkCommand.Vm,
        ["--vm-report"] = BenchmarkCommand.VmReport,
        ["--vm-extended"] = BenchmarkCommand.VmExtended,
        ["--vm-report-extended"] = BenchmarkCommand.VmReportExtended,
        ["--vm-quick"] = BenchmarkCommand.VmQuick,
        ["--vm-report-quick"] = BenchmarkCommand.VmReportQuick,
        ["--vm-nightly"] = BenchmarkCommand.VmNightly,
        ["--vm-report-nightly"] = BenchmarkCommand.VmReportNightly,
        ["--vm-concurrency"] = BenchmarkCommand.VmConcurrency,
        ["--vm-report-concurrency"] = BenchmarkCommand.VmReportConcurrency,
        ["--cross-mode"] = BenchmarkCommand.CrossMode,
        ["--cross-mode-report"] = BenchmarkCommand.CrossModeReport,
        ["--p2p3-report"] = BenchmarkCommand.P2P3Report,
        ["--vm-object-diagnose"] = BenchmarkCommand.VmObjectDiagnose,
        ["--phase5-suite"] = BenchmarkCommand.Phase5Suite,
        ["--compile-churn"] = BenchmarkCommand.CompileChurn,
        ["--closure-app"] = BenchmarkCommand.ClosureApp,
        ["--vm-tiering"] = BenchmarkCommand.VmTiering,
        ["--interpreter-report"] = BenchmarkCommand.InterpreterReport
    };

    public static BenchmarkCommand Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
        {
            return BenchmarkCommand.DefaultParserBenchmark;
        }

        return Commands.GetValueOrDefault(args[0], BenchmarkCommand.DefaultParserBenchmark);
    }

    /// <summary>
    /// BenchmarkDotNet 自身的帮助/列表参数。它们只输出信息、不产生基准摘要，属正常结束。
    /// </summary>
    public static bool IsInformationRequest(IReadOnlyList<string> args) =>
        args.Any(arg =>
            string.Equals(arg, "--help", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(arg, "-h", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(arg, "--list", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 提取命令开关之后透传给 BenchmarkDotNet 或自定义报告器的剩余参数。
    /// 默认 Parser 基准没有命令开关，BenchmarkDotNet 参数（如 --filter）全部透传。
    /// </summary>
    public static string[] GetRemainingArgs(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
        {
            return [];
        }

        return Commands.ContainsKey(args[0]) ? [.. args.Skip(1)] : [.. args];
    }
}
