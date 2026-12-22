using Old8Lang.Benchmarks.Benchmarks.VM.Reports;

namespace Old8Lang.Tests.Integration.Benchmarks;

public class VMPerformanceReportTests : IDisposable
{
    private readonly string _tempRoot;

    public VMPerformanceReportTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "vm-report-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void GenerateFromBenchmarkArtifacts_WithValidCsv_GeneratesMarkdownAndJson()
    {
        var artifactsDir = Path.Combine(_tempRoot, "artifacts");
        var reportsDir = Path.Combine(_tempRoot, "reports");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        var csvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMModePerformanceBenchmarks-report.csv");
        File.WriteAllText(csvPath, BuildSampleCsv());

        var (markdownPath, jsonPath) = VMPerformanceReport.GenerateFromBenchmarkArtifacts(artifactsDir, reportsDir);

        Assert.True(File.Exists(markdownPath));
        Assert.True(File.Exists(jsonPath));

        var markdown = File.ReadAllText(markdownPath);
        Assert.Contains("Old8Lang VM Performance Report", markdown);
        Assert.Contains("VM_ArithmeticLoop", markdown);
        Assert.Contains("30.508", markdown);
        Assert.Contains("3690045", markdown);
        Assert.Contains("N/A", markdown);
    }

    [Fact]
    public void GenerateExtendedFromBenchmarkArtifacts_WithValidCsv_GeneratesExtendedReports()
    {
        var artifactsDir = Path.Combine(_tempRoot, "artifacts-extended");
        var reportsDir = Path.Combine(_tempRoot, "reports-extended");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        var csvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMExtendedPerformanceBenchmarks-report.csv");
        File.WriteAllText(csvPath, BuildExtendedCsv());

        var (markdownPath, jsonPath) = VMPerformanceReport.GenerateExtendedFromBenchmarkArtifacts(artifactsDir, reportsDir);
        var markdown = File.ReadAllText(markdownPath);
        var json = File.ReadAllText(jsonPath);

        Assert.Contains("Old8Lang Extended VM Performance Report", markdown);
        Assert.Contains("## Concurrency", markdown);
        Assert.Contains("Threshold(%)", markdown);
        Assert.Contains("\"Category\": \"Concurrency\"", json);
        Assert.Contains("\"Status\": \"N/A\"", json);
    }

    [Fact]
    public void GenerateExtendedFromBenchmarkArtifacts_WithCategoryThresholds_AssignsExpectedStatus()
    {
        var artifactsDir = Path.Combine(_tempRoot, "artifacts-extended-baseline");
        var reportsDir = Path.Combine(_tempRoot, "reports-extended-baseline");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        var baselineJsonPath = Path.Combine(reportsDir, "VM_Extended_Performance_Report_20260101_000000.json");
        File.WriteAllText(baselineJsonPath, BuildThresholdBaselineJson());
        File.SetLastWriteTimeUtc(baselineJsonPath, DateTime.UtcNow.AddMinutes(-1));

        var csvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMExtendedPerformanceBenchmarks-report.csv");
        File.WriteAllText(csvPath, BuildThresholdCsv());

        var (_, jsonPath) = VMPerformanceReport.GenerateExtendedFromBenchmarkArtifacts(artifactsDir, reportsDir);
        var json = File.ReadAllText(jsonPath);

        Assert.Contains("\"Scenario\": \"VMX_LargeFile_CompileOnly_10k\"", json);
        Assert.Contains("\"RegressionThresholdPercent\": 8", json);
        Assert.Contains("\"Status\": \"FAIL\"", json);

        Assert.Contains("\"Scenario\": \"VMX_Edge_HighArgCount_CallHotPath\"", json);
        Assert.Contains("\"RegressionThresholdPercent\": 10", json);

        Assert.Contains("\"Scenario\": \"VMX_Concurrency_Channel_SPSC_Throughput\"", json);
        Assert.Contains("\"RegressionThresholdPercent\": 12", json);
    }

    [Fact]
    public void GenerateQuickAndNightlyReports_ProducesFilesAndNightlyFailCanBeDetected()
    {
        var artifactsDir = Path.Combine(_tempRoot, "artifacts-quick-nightly");
        var reportsDir = Path.Combine(_tempRoot, "reports-quick-nightly");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        var quickBaseline = Path.Combine(reportsDir, "VM_Quick_Performance_Report_20260101_000000.json");
        File.WriteAllText(quickBaseline, "{\"Scenarios\":[]}");
        File.SetLastWriteTimeUtc(quickBaseline, DateTime.UtcNow.AddMinutes(-2));

        var nightlyBaseline = Path.Combine(reportsDir, "VM_Nightly_Performance_Report_20260101_000000.json");
        File.WriteAllText(nightlyBaseline, BuildNightlyBaselineJson());
        File.SetLastWriteTimeUtc(nightlyBaseline, DateTime.UtcNow.AddMinutes(-1));

        var quickCsvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMQuickPerformanceBenchmarks-report.csv");
        File.WriteAllText(quickCsvPath, BuildQuickCsv());

        var nightlyCsvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMNightlyPerformanceBenchmarks-report.csv");
        File.WriteAllText(nightlyCsvPath, BuildNightlyCsvWithFail());

        var (quickMd, quickJson) = VMPerformanceReport.GenerateQuickFromBenchmarkArtifacts(artifactsDir, reportsDir);
        var (nightlyMd, nightlyJson) = VMPerformanceReport.GenerateNightlyFromBenchmarkArtifacts(artifactsDir, reportsDir);

        Assert.True(File.Exists(quickMd));
        Assert.True(File.Exists(quickJson));
        Assert.True(File.Exists(nightlyMd));
        Assert.True(File.Exists(nightlyJson));
        Assert.True(VMPerformanceReport.HasFailStatus(nightlyJson));
    }

    [Fact]
    public void GenerateQuickFromBenchmarkArtifacts_WithNaScenarioAndLog_ProducesFailAndFailureReason()
    {
        var artifactsDir = Path.Combine(_tempRoot, "artifacts-quick-fail-reason");
        var reportsDir = Path.Combine(_tempRoot, "reports-quick-fail-reason");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        var quickCsvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMQuickPerformanceBenchmarks-report.csv");
        File.WriteAllText(quickCsvPath, BuildQuickCsvWithNaScenario());

        var quickLogPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMQuickPerformanceBenchmarks-20260302-001859.log");
        File.WriteAllText(quickLogPath, BuildQuickFailureLog());

        var (markdownPath, jsonPath) = VMPerformanceReport.GenerateQuickFromBenchmarkArtifacts(artifactsDir, reportsDir);
        var markdown = File.ReadAllText(markdownPath);
        var json = File.ReadAllText(jsonPath);

        Assert.Contains("VMXQ_Concurrency_Channel_MPMC_4Workers", markdown);
        Assert.Contains("| FAIL |", markdown);
        Assert.Contains("FailureReason", markdown);
        Assert.Contains("Old8Lang.Error.InvalidOperationError", markdown);

        Assert.Contains("\"Scenario\": \"VMXQ_Concurrency_Channel_MPMC_4Workers\"", json);
        Assert.Contains("\"Status\": \"FAIL\"", json);
        Assert.Contains("\"FailureReason\":", json);
        Assert.Contains("ChannelSend", json);
        Assert.Contains("The asynchronous operation has not completed.", json);
        Assert.True(VMPerformanceReport.HasFailStatus(jsonPath));
    }

    [Fact]
    public void GenerateQuickFromBenchmarkArtifacts_WithSameScenarioMultipleJobs_ProducesPerJobAndAggregateViews()
    {
        var artifactsDir = Path.Combine(_tempRoot, "artifacts-quick-multi-job");
        var reportsDir = Path.Combine(_tempRoot, "reports-quick-multi-job");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        var baselinePath = Path.Combine(reportsDir, "VM_Quick_Performance_Report_20260101_000000.json");
        File.WriteAllText(baselinePath, BuildQuickMultiJobBaselineJson());
        File.SetLastWriteTimeUtc(baselinePath, DateTime.UtcNow.AddMinutes(-1));

        var quickCsvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMQuickPerformanceBenchmarks-report.csv");
        File.WriteAllText(quickCsvPath, BuildQuickMultiJobCsv());

        var (markdownPath, jsonPath) = VMPerformanceReport.GenerateQuickFromBenchmarkArtifacts(artifactsDir, reportsDir);
        var markdown = File.ReadAllText(markdownPath);
        var json = File.ReadAllText(jsonPath);

        Assert.Contains("Per-Job Details", markdown);
        Assert.Contains("Scenario Aggregate (Median)", markdown);
        Assert.Contains("| VMXQ_Edge_HighArgCount_CallHotPath | Job-A |", markdown);
        Assert.Contains("| VMXQ_Edge_HighArgCount_CallHotPath | Job-B |", markdown);
        Assert.Contains("| VMXQ_Edge_HighArgCount_CallHotPath | 2 |", markdown);

        Assert.Contains("\"Job\": \"Job-A\"", json);
        Assert.Contains("\"Job\": \"Job-B\"", json);
        Assert.Contains("\"AggregatedScenarios\":", json);
        Assert.Contains("\"JobCount\": 2", json);
    }

    [Fact]
    public void GenerateFromBenchmarkArtifacts_WhenCsvMissing_ThrowsFileNotFoundException()
    {
        var artifactsDir = Path.Combine(_tempRoot, "missing-artifacts");
        var reportsDir = Path.Combine(_tempRoot, "missing-reports");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        var exception = Assert.Throws<FileNotFoundException>(() =>
            VMPerformanceReport.GenerateFromBenchmarkArtifacts(artifactsDir, reportsDir));

        Assert.Contains("未找到 VM BenchmarkDotNet 报告 CSV", exception.Message);
    }

    [Fact]
    public void GetFailureSummary_WithRegressionFail_ReportsScenarioAndDelta()
    {
        var artifactsDir = Path.Combine(_tempRoot, "artifacts-gate");
        var reportsDir = Path.Combine(_tempRoot, "reports-gate");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        var baselinePath = Path.Combine(reportsDir, "VM_Quick_Performance_Report_20260101_000000.json");
        File.WriteAllText(baselinePath, BuildQuickThresholdBaselineJson());
        File.SetLastWriteTimeUtc(baselinePath, DateTime.UtcNow.AddMinutes(-1));

        var quickCsvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMQuickPerformanceBenchmarks-report.csv");
        File.WriteAllText(quickCsvPath, BuildQuickRegressionCsv());

        var (_, jsonPath) = VMPerformanceReport.GenerateQuickFromBenchmarkArtifacts(artifactsDir, reportsDir);

        var failures = VMPerformanceReport.GetFailureSummary(jsonPath);

        Assert.True(VMPerformanceReport.HasFailStatus(jsonPath));
        Assert.Contains(failures, entry => entry.StartsWith("job:", StringComparison.Ordinal));
        Assert.Contains(failures, entry => entry.StartsWith("aggregate:", StringComparison.Ordinal));
        Assert.Contains(failures, entry => entry.Contains("VMXQ_Edge_HighArgCount_CallHotPath", StringComparison.Ordinal));
        Assert.Contains(failures, entry => entry.Contains("MeanΔ=", StringComparison.Ordinal));
    }

    [Fact]
    public void GetFailureSummary_WhenAllScenariosPass_ReturnsEmpty()
    {
        var artifactsDir = Path.Combine(_tempRoot, "artifacts-gate-pass");
        var reportsDir = Path.Combine(_tempRoot, "reports-gate-pass");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        var baselinePath = Path.Combine(reportsDir, "VM_Quick_Performance_Report_20260101_000000.json");
        File.WriteAllText(baselinePath, BuildQuickThresholdBaselineJson());
        File.SetLastWriteTimeUtc(baselinePath, DateTime.UtcNow.AddMinutes(-1));

        var quickCsvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMQuickPerformanceBenchmarks-report.csv");
        File.WriteAllText(quickCsvPath, BuildQuickPassingCsv());

        var (_, jsonPath) = VMPerformanceReport.GenerateQuickFromBenchmarkArtifacts(artifactsDir, reportsDir);

        Assert.False(VMPerformanceReport.HasFailStatus(jsonPath));
        Assert.Empty(VMPerformanceReport.GetFailureSummary(jsonPath));
    }

    /// <summary>
    /// 基线带有 StdDev 时，略高于固定阈值但落在噪声范围内的回归不应阻断（NoiseFloor 生效）。
    /// </summary>
    [Fact]
    public void GenerateQuickFromBenchmarkArtifacts_WithNoisyBaseline_DoesNotFailWithinNoiseFloor()
    {
        var artifactsDir = Path.Combine(_tempRoot, "artifacts-noise-floor-pass");
        var reportsDir = Path.Combine(_tempRoot, "reports-noise-floor-pass");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        var baselinePath = Path.Combine(reportsDir, "VM_Quick_Performance_Report_20260101_000000.json");
        File.WriteAllText(baselinePath, BuildQuickNoisyBaselineJson(meanMs: 100.0, stdDevMs: 6.0));
        File.SetLastWriteTimeUtc(baselinePath, DateTime.UtcNow.AddMinutes(-1));

        // +14%：超过 Edge 分类的 10% 固定阈值，但两次运行的相对标准差合成后约 16 个百分点，
        // 有效阈值约 26%，应判为 PASS 而不是 FAIL。
        var quickCsvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMQuickPerformanceBenchmarks-report.csv");
        File.WriteAllText(quickCsvPath, BuildQuickHighVarCsv(meanMs: 114.0, stdDevMs: 6.0));

        var (_, jsonPath) = VMPerformanceReport.GenerateQuickFromBenchmarkArtifacts(artifactsDir, reportsDir);
        var json = File.ReadAllText(jsonPath);

        Assert.Contains("\"NoiseFloorPercent\":", json);
        Assert.DoesNotContain("\"NoiseFloorPercent\": null", json);
        Assert.False(VMPerformanceReport.HasFailStatus(jsonPath));
        Assert.Empty(VMPerformanceReport.GetFailureSummary(jsonPath));
    }

    /// <summary>
    /// 噪声容忍度只能吸收噪声，不能掩盖真实回归：远超「阈值 + 噪声容忍度」时仍然 FAIL。
    /// </summary>
    [Fact]
    public void GenerateQuickFromBenchmarkArtifacts_WithNoisyBaseline_StillFailsOnLargeRegression()
    {
        var artifactsDir = Path.Combine(_tempRoot, "artifacts-noise-floor-fail");
        var reportsDir = Path.Combine(_tempRoot, "reports-noise-floor-fail");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        var baselinePath = Path.Combine(reportsDir, "VM_Quick_Performance_Report_20260101_000000.json");
        File.WriteAllText(baselinePath, BuildQuickNoisyBaselineJson(meanMs: 100.0, stdDevMs: 6.0));
        File.SetLastWriteTimeUtc(baselinePath, DateTime.UtcNow.AddMinutes(-1));

        var quickCsvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMQuickPerformanceBenchmarks-report.csv");
        File.WriteAllText(quickCsvPath, BuildQuickHighVarCsv(meanMs: 160.0, stdDevMs: 6.0));

        var (markdownPath, jsonPath) = VMPerformanceReport.GenerateQuickFromBenchmarkArtifacts(artifactsDir, reportsDir);

        Assert.True(VMPerformanceReport.HasFailStatus(jsonPath));
        Assert.Contains("NoiseFloor(%)", File.ReadAllText(markdownPath));

        var failures = VMPerformanceReport.GetFailureSummary(jsonPath);
        Assert.NotEmpty(failures);
        Assert.Contains(failures, entry => entry.Contains("Threshold=", StringComparison.Ordinal));
        Assert.Contains(failures, entry =>
            entry.StartsWith("job:", StringComparison.Ordinal) && entry.Contains("NoiseFloor=", StringComparison.Ordinal));
        Assert.Contains(failures, entry =>
            entry.StartsWith("aggregate:", StringComparison.Ordinal) && entry.Contains("NoiseFloor=", StringComparison.Ordinal));
    }

    /// <summary>
    /// 静态基线只记均值（无 StdDev）时没有噪声容忍度，行为与旧版固定阈值一致。
    /// </summary>
    [Fact]
    public void GenerateQuickFromBenchmarkArtifacts_WithMeanOnlyBaseline_HasNoNoiseFloor()
    {
        var artifactsDir = Path.Combine(_tempRoot, "artifacts-noise-floor-none");
        var reportsDir = Path.Combine(_tempRoot, "reports-noise-floor-none");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        var baselinePath = Path.Combine(reportsDir, "VM_Quick_Performance_Report_20260101_000000.json");
        File.WriteAllText(baselinePath, BuildQuickThresholdBaselineJson());
        File.SetLastWriteTimeUtc(baselinePath, DateTime.UtcNow.AddMinutes(-1));

        var quickCsvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMQuickPerformanceBenchmarks-report.csv");
        File.WriteAllText(quickCsvPath, BuildQuickRegressionCsv());

        var (_, jsonPath) = VMPerformanceReport.GenerateQuickFromBenchmarkArtifacts(artifactsDir, reportsDir);
        var json = File.ReadAllText(jsonPath);

        Assert.Contains("\"NoiseFloorPercent\": null", json);
        Assert.True(VMPerformanceReport.HasFailStatus(jsonPath));
    }

    [Fact]
    public void GenerateQuickFromBenchmarkArtifacts_WithExplicitBaselineEnvironmentVariable_UsesOnlyThatFile()
    {
        var artifactsDir = Path.Combine(_tempRoot, "artifacts-explicit-baseline");
        var reportsDir = Path.Combine(_tempRoot, "reports-explicit-baseline");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        // 目录里存在一份会导致 FAIL 的历史报告，但显式基线指向一个缺失文件：
        // 这种情况下必须「没有基线」（状态 N/A），不得回退到历史报告。
        var staleBaseline = Path.Combine(reportsDir, "VM_Quick_Performance_Report_20260101_000000.json");
        File.WriteAllText(staleBaseline, BuildQuickThresholdBaselineJson());
        File.SetLastWriteTimeUtc(staleBaseline, DateTime.UtcNow.AddMinutes(-1));

        var quickCsvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMQuickPerformanceBenchmarks-report.csv");
        File.WriteAllText(quickCsvPath, BuildQuickRegressionCsv());

        var missingBaseline = Path.Combine(_tempRoot, "no-such-baseline.json");
        var previous = Environment.GetEnvironmentVariable(VMPerformanceReport.ExplicitBaselineEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(
                VMPerformanceReport.ExplicitBaselineEnvironmentVariable,
                missingBaseline);

            var (_, jsonPath) = VMPerformanceReport.GenerateQuickFromBenchmarkArtifacts(artifactsDir, reportsDir);
            var json = File.ReadAllText(jsonPath);

            Assert.Contains("\"BaselineJson\": null", json);
            Assert.Contains("\"Status\": \"N/A\"", json);
            Assert.False(VMPerformanceReport.HasFailStatus(jsonPath));
        }
        finally
        {
            Environment.SetEnvironmentVariable(
                VMPerformanceReport.ExplicitBaselineEnvironmentVariable,
                previous);
        }
    }

    [Fact]
    public void GenerateQuickFromBenchmarkArtifacts_WithMultipleHistoricalReports_PicksNewestByFileName()
    {
        var artifactsDir = Path.Combine(_tempRoot, "artifacts-baseline-order");
        var reportsDir = Path.Combine(_tempRoot, "reports-baseline-order");
        Directory.CreateDirectory(artifactsDir);
        Directory.CreateDirectory(reportsDir);

        // 两份历史报告 mtime 相同（模拟 git 检出后的状态），必须按文件名里的时间戳取最新那份。
        var older = Path.Combine(reportsDir, "VM_Quick_Performance_Report_20260101_000000.json");
        var newer = Path.Combine(reportsDir, "VM_Quick_Performance_Report_20260202_000000.json");
        File.WriteAllText(older, BuildQuickThresholdBaselineJson());
        File.WriteAllText(newer, BuildQuickMultiJobBaselineJson());
        var sharedTimestamp = DateTime.UtcNow.AddMinutes(-5);
        File.SetLastWriteTimeUtc(older, sharedTimestamp);
        File.SetLastWriteTimeUtc(newer, sharedTimestamp);

        var quickCsvPath = Path.Combine(artifactsDir, "Old8Lang.Benchmarks.VMQuickPerformanceBenchmarks-report.csv");
        File.WriteAllText(quickCsvPath, BuildQuickMultiJobCsv());

        var (_, jsonPath) = VMPerformanceReport.GenerateQuickFromBenchmarkArtifacts(artifactsDir, reportsDir);
        var json = File.ReadAllText(jsonPath);

        Assert.Contains($"\"BaselineJson\": \"{newer.Replace("\\", "\\\\")}\"", json);
    }

    private static string BuildQuickRegressionCsv()
    {
        return string.Join(
            Environment.NewLine,
            "Method,Job,Runtime,WarmupCount,IterationCount,Mean,StdDev,Allocated",
            "VMXQ_Edge_HighArgCount_CallHotPath,DefaultJob,.NET 10.0,1,4,150.000 ms,1.000 ms,2.00 MB");
    }

    private static string BuildQuickThresholdBaselineJson()
    {
        return """
               {
                 "GeneratedAt": "2026-01-01T00:00:00+08:00",
                 "Scenarios": [
                   {
                     "Scenario": "VMXQ_Edge_HighArgCount_CallHotPath",
                     "MeanMs": 100.0
                   }
                 ]
               }
               """;
    }

    private static string BuildQuickPassingCsv()
    {
        return string.Join(
            Environment.NewLine,
            "Method,Job,Runtime,WarmupCount,IterationCount,Mean,StdDev,Allocated",
            "VMXQ_Edge_HighArgCount_CallHotPath,DefaultJob,.NET 10.0,1,4,99.000 ms,1.000 ms,2.00 MB");
    }

    private static string BuildSampleCsv()
    {
        return string.Join(
            Environment.NewLine,
            "Method,Job,Runtime,WarmupCount,IterationCount,Mean,StdDev,Allocated",
            "VM_ArithmeticLoop,DefaultJob,.NET 10.0,3,8,30.508 ms,1.337 ms,3603.56 KB",
            "VM_DenseFunctionCall,DefaultJob,.NET 10.0,3,8,115.061 ms,2.113 ms,8403.61 KB",
            "VM_DefaultAndNamedArgs,DefaultJob,.NET 10.0,3,8,54.248 ms,3.667 ms,9834.78 KB");
    }

    private static string BuildExtendedCsv()
    {
        return string.Join(
            Environment.NewLine,
            "Method,Job,Runtime,WarmupCount,IterationCount,Mean,StdDev,Allocated",
            "VMX_LargeFile_CompileOnly_10k,DefaultJob,.NET 10.0,1,6,100.000 ms,2.000 ms,5.00 MB",
            "VMX_Edge_HighArgCount_CallHotPath,DefaultJob,.NET 10.0,1,6,40.000 ms,1.000 ms,2.00 MB",
            "VMX_Concurrency_Channel_SPSC_Throughput,DefaultJob,.NET 10.0,1,6,80.000 ms,1.200 ms,4.00 MB");
    }

    private static string BuildThresholdCsv()
    {
        return string.Join(
            Environment.NewLine,
            "Method,Job,Runtime,WarmupCount,IterationCount,Mean,StdDev,Allocated",
            "VMX_LargeFile_CompileOnly_10k,DefaultJob,.NET 10.0,1,6,109.000 ms,1.000 ms,5.00 MB",
            "VMX_Edge_HighArgCount_CallHotPath,DefaultJob,.NET 10.0,1,6,109.000 ms,1.000 ms,2.00 MB",
            "VMX_Concurrency_Channel_SPSC_Throughput,DefaultJob,.NET 10.0,1,6,111.000 ms,1.000 ms,4.00 MB");
    }

    private static string BuildQuickCsv()
    {
        return string.Join(
            Environment.NewLine,
            "Method,Job,Runtime,WarmupCount,IterationCount,Mean,StdDev,Allocated",
            "VMXQ_LargeFile_CompileAndExecute_10k,DefaultJob,.NET 10.0,1,4,95.000 ms,1.000 ms,5.00 MB");
    }

    private static string BuildQuickMultiJobCsv()
    {
        return string.Join(
            Environment.NewLine,
            "Method,Job,Runtime,WarmupCount,IterationCount,Mean,StdDev,Allocated",
            "VMXQ_Edge_HighArgCount_CallHotPath,Job-A,.NET 10.0,1,4,30.000 ms,1.000 ms,2.00 MB",
            "VMXQ_Edge_HighArgCount_CallHotPath,Job-B,.NET 10.0,1,4,34.000 ms,1.200 ms,2.20 MB");
    }

    private static string BuildNightlyCsvWithFail()
    {
        return string.Join(
            Environment.NewLine,
            "Method,Job,Runtime,WarmupCount,IterationCount,Mean,StdDev,Allocated",
            "VMXN_LargeFile_CompileAndExecute_10k,DefaultJob,.NET 10.0,3,8,110.000 ms,1.000 ms,5.00 MB");
    }

    private static string BuildQuickCsvWithNaScenario()
    {
        return string.Join(
            Environment.NewLine,
            "Method,Job,Runtime,WarmupCount,IterationCount,Mean,StdDev,Allocated",
            "VMXQ_Concurrency_Channel_MPMC_4Workers,Job-EATLBP,.NET 10.0,1,4,NA,NA,NA");
    }

    private static string BuildQuickFailureLog()
    {
        return string.Join(
            Environment.NewLine,
            "// Benchmark: VMQuickPerformanceBenchmarks.VMXQ_Concurrency_Channel_MPMC_4Workers: Job-EATLBP(IterationCount=4, WarmupCount=1)",
            "System.Reflection.TargetInvocationException: Exception has been thrown by the target of an invocation.",
            " ---> System.Reflection.TargetInvocationException: Exception has been thrown by the target of an invocation.",
            " ---> Old8Lang.Error.InvalidOperationError: 调用全局函数 ChannelSend 时发生错误: The asynchronous operation has not completed.");
    }

    private static string BuildThresholdBaselineJson()
    {
        return """
               {
                 "GeneratedAt": "2026-01-01T00:00:00+08:00",
                 "Scenarios": [
                   {
                     "Scenario": "VMX_LargeFile_CompileOnly_10k",
                     "MeanMs": 100.0
                   },
                   {
                     "Scenario": "VMX_Edge_HighArgCount_CallHotPath",
                     "MeanMs": 100.0
                   },
                   {
                     "Scenario": "VMX_Concurrency_Channel_SPSC_Throughput",
                     "MeanMs": 100.0
                   }
                 ]
               }
               """;
    }

    private static string BuildNightlyBaselineJson()
    {
        return """
               {
                 "GeneratedAt": "2026-01-01T00:00:00+08:00",
                 "Scenarios": [
                   {
                     "Scenario": "VMXN_LargeFile_CompileAndExecute_10k",
                     "MeanMs": 100.0
                   }
                 ]
               }
               """;
    }

    private static string BuildQuickMultiJobBaselineJson()
    {
        return """
               {
                 "GeneratedAt": "2026-01-01T00:00:00+08:00",
                 "Scenarios": [
                   {
                     "Scenario": "VMXQ_Edge_HighArgCount_CallHotPath",
                     "Job": "Job-A",
                     "MeanMs": 29.0
                   },
                   {
                     "Scenario": "VMXQ_Edge_HighArgCount_CallHotPath",
                     "Job": "Job-B",
                     "MeanMs": 33.0
                   }
                 ]
               }
               """;
    }

    private static string BuildQuickNoisyBaselineJson(double meanMs, double stdDevMs)
    {
        return $$"""
               {
                 "GeneratedAt": "2026-01-01T00:00:00+08:00",
                 "Scenarios": [
                   {
                     "Scenario": "VMXQ_Edge_HighArgCount_CallHotPath",
                     "MeanMs": {{meanMs}},
                     "StdDevMs": {{stdDevMs}}
                   }
                 ]
               }
               """;
    }

    private static string BuildQuickHighVarCsv(double meanMs, double stdDevMs)
    {
        return string.Join(
            Environment.NewLine,
            "Method,Job,Runtime,WarmupCount,IterationCount,Mean,StdDev,Allocated",
            $"VMXQ_Edge_HighArgCount_CallHotPath,DefaultJob,.NET 10.0,1,4,{meanMs:F3} ms,{stdDevMs:F3} ms,2.00 MB");
    }

    public void Dispose()
    {
        if (!Directory.Exists(_tempRoot))
        {
            return;
        }

        try
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略清理失败，避免影响测试结果
        }
    }
}
