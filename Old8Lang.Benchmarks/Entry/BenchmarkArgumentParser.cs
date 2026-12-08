namespace Old8Lang.Benchmarks.Entry;

/// <summary>
/// 命令行参数解析器。
/// </summary>
internal static class BenchmarkArgumentParser
{
    public static BenchmarkCommand Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
        {
            return BenchmarkCommand.DefaultParserBenchmark;
        }

        return args[0] switch
        {
            "--validate" => BenchmarkCommand.Validate,
            "--vm-diagnose" => BenchmarkCommand.VmDiagnose,
            "--quick" => BenchmarkCommand.QuickCompare,
            "--vm" => BenchmarkCommand.Vm,
            "--vm-report" => BenchmarkCommand.VmReport,
            "--vm-extended" => BenchmarkCommand.VmExtended,
            "--vm-report-extended" => BenchmarkCommand.VmReportExtended,
            "--vm-quick" => BenchmarkCommand.VmQuick,
            "--vm-report-quick" => BenchmarkCommand.VmReportQuick,
            "--vm-nightly" => BenchmarkCommand.VmNightly,
            "--vm-report-nightly" => BenchmarkCommand.VmReportNightly,
            "--vm-concurrency" => BenchmarkCommand.VmConcurrency,
            "--vm-report-concurrency" => BenchmarkCommand.VmReportConcurrency,
            "--cross-mode" => BenchmarkCommand.CrossMode,
            "--cross-mode-report" => BenchmarkCommand.CrossModeReport,
            "--p2p3-report" => BenchmarkCommand.P2P3Report,
            "--vm-object-diagnose" => BenchmarkCommand.VmObjectDiagnose,
            "--phase5-suite" => BenchmarkCommand.Phase5Suite,
            "--compile-churn" => BenchmarkCommand.CompileChurn,
            "--closure-app" => BenchmarkCommand.ClosureApp,
            _ => BenchmarkCommand.DefaultParserBenchmark
        };
    }

    /// <summary>
    /// 提取命令开关之后透传给 BenchmarkDotNet 或自定义报告器的剩余参数。
    /// </summary>
    public static string[] GetRemainingArgs(IReadOnlyList<string> args)
    {
        if (args.Count <= 1)
        {
            return [];
        }

        return args.Skip(1).ToArray();
    }
}
