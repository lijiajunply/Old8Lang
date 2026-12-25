using BenchmarkDotNet.Running;
using Old8Lang.Benchmarks.Benchmarks.CrossMode;
using Old8Lang.Benchmarks.Benchmarks.Interpreter.Sampling;
using Old8Lang.Benchmarks.Benchmarks.Parser;
using Old8Lang.Benchmarks.Benchmarks.Reflection;
using Old8Lang.Benchmarks.Benchmarks.VM.Reports;
using Old8Lang.Benchmarks.Benchmarks.VM.Suites;
using Old8Lang.Benchmarks.Benchmarks.VM.Tiering;
using Old8Lang.Benchmarks.Tools;

namespace Old8Lang.Benchmarks.Entry;

/// <summary>
/// Benchmark 项目入口逻辑。
/// </summary>
internal static class BenchmarkProgram
{
    public static int Run(string[] args)
    {
        Console.WriteLine("=== Old8Lang 性能基准测试 ===\n");

        var command = BenchmarkArgumentParser.Parse(args);
        var remainingArgs = BenchmarkArgumentParser.GetRemainingArgs(args);
        return command switch
        {
            BenchmarkCommand.Validate => RunValidate(),
            BenchmarkCommand.VmDiagnose => RunVmDiagnose(),
            BenchmarkCommand.QuickCompare => RunQuickCompare(),
            BenchmarkCommand.Vm => RunVmBenchmarksAndOptionalReport(generateReport: false, remainingArgs),
            BenchmarkCommand.VmReport => RunVmBenchmarksAndOptionalReport(generateReport: true, remainingArgs),
            BenchmarkCommand.VmExtended => RunExtendedVmBenchmarksAndOptionalReport(generateReport: false),
            BenchmarkCommand.VmReportExtended => RunExtendedVmBenchmarksAndOptionalReport(generateReport: true),
            BenchmarkCommand.VmQuick => RunQuickVmBenchmarksAndOptionalReport(generateReport: false),
            BenchmarkCommand.VmReportQuick => RunQuickVmBenchmarksAndOptionalReport(generateReport: true),
            BenchmarkCommand.VmNightly => RunNightlyVmBenchmarksAndOptionalReport(generateReport: false),
            BenchmarkCommand.VmReportNightly => RunNightlyVmBenchmarksAndOptionalReport(generateReport: true),
            BenchmarkCommand.VmConcurrency => RunConcurrencyVmBenchmarksAndOptionalReport(generateReport: false),
            BenchmarkCommand.VmReportConcurrency => RunConcurrencyVmBenchmarksAndOptionalReport(generateReport: true),
            BenchmarkCommand.CrossMode => RunCrossModeBenchmarks(remainingArgs),
            BenchmarkCommand.CrossModeReport => RunCrossModeReport(remainingArgs),
            BenchmarkCommand.P2P3Report => RunP2P3Report(remainingArgs),
            BenchmarkCommand.VmObjectDiagnose => RunVmObjectDiagnose(),
            BenchmarkCommand.Phase5Suite => Phase5WorkloadRunner.Run(remainingArgs),
            BenchmarkCommand.CompileChurn => CompileChurnRunner.Run(remainingArgs),
            BenchmarkCommand.ClosureApp => ClosureAppBenchmarkRunner.Run(remainingArgs),
            BenchmarkCommand.VmTiering => VmTieringBenchmarkRunner.Run(remainingArgs),
            BenchmarkCommand.InterpreterReport => InterpreterReportRunner.Run(remainingArgs),
            _ => RunDefaultParserBenchmarks(remainingArgs)
        };
    }

    private static int RunVmObjectDiagnose()
    {
        Console.WriteLine("运行 VM 对象分配斜率诊断...\n");
        VmObjectAllocationDiagnostics.Run();
        return 0;
    }

    private static int RunCrossModeBenchmarks(string[] remainingArgs)
    {
        Console.WriteLine("运行三端（解释器 / IL / VM）与 C# 对照基准（BenchmarkDotNet）...\n");
        if (remainingArgs.Length > 0)
        {
            BenchmarkSwitcher.FromTypes([typeof(CrossModeComparisonBenchmarks)]).Run(remainingArgs);
        }
        else
        {
            BenchmarkRunner.Run<CrossModeComparisonBenchmarks>();
        }
        return 0;
    }

    private static int RunCrossModeReport(string[] remainingArgs) =>
        RunScenarioReport(
            remainingArgs,
            Path.Combine(Directory.GetCurrentDirectory(), "Reports", "CrossMode"),
            scenarios: null);

    private static int RunP2P3Report(string[] remainingArgs) =>
        RunScenarioReport(
            remainingArgs,
            Path.Combine(Directory.GetCurrentDirectory(),
                "changes", "2026-12-07-语法增强与性能演进方案", "artifacts", "perf", "results"),
            P2P3ScenarioCatalog.GetScenarios());

    private static int RunScenarioReport(
        string[] remainingArgs,
        string defaultOutputDir,
        IReadOnlyList<CrossModeScenario>? scenarios)
    {
        Console.WriteLine("运行三端（解释器 / IL / VM）与 C# 分层性能基线采集...\n");
        string outputDir = defaultOutputDir;
        string? filter = null;
        string label = "baseline";
        int warmup = 2;
        int rounds = 7;

        for (int i = 0; i < remainingArgs.Length; i++)
        {
            switch (remainingArgs[i])
            {
                case "--out" when i + 1 < remainingArgs.Length:
                    outputDir = remainingArgs[++i];
                    break;
                case "--filter" when i + 1 < remainingArgs.Length:
                    filter = remainingArgs[++i];
                    break;
                case "--label" when i + 1 < remainingArgs.Length:
                    label = remainingArgs[++i];
                    break;
                case "--warmup" when i + 1 < remainingArgs.Length && int.TryParse(remainingArgs[i + 1], out var w):
                    warmup = w;
                    i++;
                    break;
                case "--rounds" when i + 1 < remainingArgs.Length && int.TryParse(remainingArgs[i + 1], out var r):
                    rounds = r;
                    i++;
                    break;
            }
        }

        var (mdPath, jsonPath, report) = CrossModeBaselineRunner.Run(new CrossModeBaselineRunner.Options(
            OutputDirectory: outputDir,
            Filter: filter,
            WarmupIterations: warmup,
            MeasureIterations: rounds,
            Label: label,
            Scenarios: scenarios));

        Console.WriteLine($"三端对照 Markdown 报告: {mdPath}");
        Console.WriteLine($"三端对照 JSON 报告: {jsonPath}");
        if (report.HasFailures)
        {
            Console.WriteLine($"三端对照检测到 {report.FailedMetricCount} 个失败/不支持项，返回非零退出码。");
            return 1;
        }

        return 0;
    }

    private static int RunValidate()
    {
        Console.WriteLine("运行性能验证测试...\n");
        PerformanceValidator.Run();
        return 0;
    }

    private static int RunQuickCompare()
    {
        Console.WriteLine("运行快速性能对比测试...\n");
        SimpleReflectionBenchmark.Run();
        return 0;
    }

    private static int RunVmDiagnose()
    {
        Console.WriteLine("运行 VM 热点诊断...\n");
        var reportsDir = GetReportsDir();
        var reportPath = VmHotspotDiagnosticRunner.Run(reportsDir);
        Console.WriteLine($"VM 热点诊断报告: {reportPath}");
        return 0;
    }

    private static int RunDefaultParserBenchmarks(string[] remainingArgs)
    {
        Console.WriteLine("测试词法分析和语法分析的性能\n");
        var summaries = new List<BenchmarkDotNet.Reports.Summary>();
        if (remainingArgs.Length > 0)
        {
            summaries.AddRange(BenchmarkSwitcher
                .FromTypes([
                    typeof(ParserCoreBenchmark),
                    typeof(ParserCorpusBatchBenchmark),
                    typeof(ParserHotspotBenchmark),
                    typeof(ParserLargeValidBenchmark)
                ])
                .Run(remainingArgs));
        }
        else
        {
            summaries.Add(BenchmarkRunner.Run<ParserCoreBenchmark>());
            summaries.Add(BenchmarkRunner.Run<ParserCorpusBatchBenchmark>());
            summaries.Add(BenchmarkRunner.Run<ParserHotspotBenchmark>());
            summaries.Add(BenchmarkRunner.Run<ParserLargeValidBenchmark>());
        }

        if (summaries.Count == 0)
        {
            if (BenchmarkArgumentParser.IsInformationRequest(remainingArgs))
            {
                return 0;
            }

            Console.Error.WriteLine("没有匹配的基准用例，请检查 --filter 参数。");
            return 1;
        }

        var failed = summaries.Count(summary => summary.HasCriticalValidationErrors);
        if (failed > 0)
        {
            Console.Error.WriteLine($"{failed} 个基准存在验证错误，返回非零退出码。");
            return 1;
        }

        Console.WriteLine("\n✅ 所有性能测试已完成！");
        Console.WriteLine("结果已保存到: BenchmarkDotNet.Artifacts/results/");
        return 0;
    }

    private static int RunVmBenchmarksAndOptionalReport(bool generateReport, string[] remainingArgs)
    {
        Console.WriteLine("运行 VM 模式基准测试（BenchmarkDotNet）...\n");
        if (remainingArgs.Length > 0)
        {
            BenchmarkSwitcher.FromTypes([typeof(VMModePerformanceBenchmarks)]).Run(remainingArgs);
        }
        else
        {
            BenchmarkRunner.Run<VMModePerformanceBenchmarks>();
        }

        if (!generateReport)
        {
            return 0;
        }

        GenerateVmReport(
            "从 BenchmarkDotNet artifacts 生成 VM 性能报告...\n",
            VMPerformanceReport.GenerateFromBenchmarkArtifacts,
            "VM");
        return 0;
    }

    private static int RunExtendedVmBenchmarksAndOptionalReport(bool generateReport)
    {
        Console.WriteLine("运行扩展 VM 模式基准测试（BenchmarkDotNet）...\n");
        BenchmarkRunner.Run<VMExtendedPerformanceBenchmarks>();

        if (!generateReport)
        {
            return 0;
        }

        GenerateVmReport(
            "从 BenchmarkDotNet artifacts 生成扩展 VM 性能报告...\n",
            VMPerformanceReport.GenerateExtendedFromBenchmarkArtifacts,
            "扩展 VM");
        return 0;
    }

    private static int RunQuickVmBenchmarksAndOptionalReport(bool generateReport)
    {
        Console.WriteLine("运行 VM Quick 基准测试（BenchmarkDotNet）...\n");
        BenchmarkRunner.Run<VMQuickPerformanceBenchmarks>();

        if (!generateReport)
        {
            return 0;
        }

        var (_, quickJsonPath) = GenerateVmReport(
            "从 BenchmarkDotNet artifacts 生成 VM Quick 性能报告...\n",
            VMPerformanceReport.GenerateQuickFromBenchmarkArtifacts,
            "VM Quick");

        return EvaluateRegressionGate(quickJsonPath, "VM Quick");
    }

    private static int RunNightlyVmBenchmarksAndOptionalReport(bool generateReport)
    {
        Console.WriteLine("运行 VM Nightly 基准测试（BenchmarkDotNet）...\n");
        BenchmarkRunner.Run<VMNightlyPerformanceBenchmarks>();

        if (!generateReport)
        {
            return 0;
        }

        var (_, nightlyJsonPath) = GenerateVmReport(
            "从 BenchmarkDotNet artifacts 生成 VM Nightly 性能报告...\n",
            VMPerformanceReport.GenerateNightlyFromBenchmarkArtifacts,
            "VM Nightly");

        return EvaluateRegressionGate(nightlyJsonPath, "VM Nightly");
    }

    /// <summary>
    /// 基准回归门禁：报告中出现 FAIL 场景时返回非零退出码，供 CI 阻断。
    /// </summary>
    private static int EvaluateRegressionGate(string reportJsonPath, string reportLabel)
    {
        var failures = VMPerformanceReport.GetFailureSummary(reportJsonPath);
        if (failures.Count == 0)
        {
            Console.WriteLine($"{reportLabel} 基准门禁通过：没有 FAIL 场景。");
            return 0;
        }

        Console.WriteLine($"{reportLabel} 基准门禁未通过，检测到 {failures.Count} 个 FAIL 场景：");
        foreach (var failure in failures)
        {
            Console.WriteLine($"  - {failure}");
        }

        Console.WriteLine("如需调整阈值或基线，请查看 Reports/Baselines/ 与基准报告中的 Threshold 列。");
        return 1;
    }

    private static int RunConcurrencyVmBenchmarksAndOptionalReport(bool generateReport)
    {
        Console.WriteLine("运行 VM 并发/异步专项基准测试（BenchmarkDotNet）...\n");
        BenchmarkRunner.Run<VMConcurrencyPerformanceBenchmarks>();

        if (!generateReport)
        {
            return 0;
        }

        GenerateVmReport(
            "从 BenchmarkDotNet artifacts 生成 VM 并发/异步专项报告...\n",
            VMPerformanceReport.GenerateConcurrencyFromBenchmarkArtifacts,
            "VM Concurrency");
        return 0;
    }

    private static (string markdownPath, string jsonPath) GenerateVmReport(
        string generationMessage,
        Func<string, string, (string markdownPath, string jsonPath)> generator,
        string reportLabel)
    {
        Console.WriteLine(generationMessage);
        var artifactsDir = GetArtifactsDir();
        var reportsDir = GetReportsDir();
        var (markdownPath, jsonPath) = generator(artifactsDir, reportsDir);

        Console.WriteLine($"{reportLabel} Markdown 报告: {markdownPath}");
        Console.WriteLine($"{reportLabel} JSON 报告: {jsonPath}");
        return (markdownPath, jsonPath);
    }

    private static string GetArtifactsDir()
    {
        return Path.Combine(Directory.GetCurrentDirectory(), "BenchmarkDotNet.Artifacts", "results");
    }

    private static string GetReportsDir()
    {
        return Path.Combine(Directory.GetCurrentDirectory(), "Reports");
    }
}
