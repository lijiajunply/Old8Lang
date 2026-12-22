using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Old8Lang.AST.Expression;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;
using Old8Lang.Modules.Official;

namespace Old8Lang.Benchmarks.Benchmarks.CrossMode;

/// <summary>
/// 三端（解释器 / IL / VM）与 C# 同环境分层基准采集器。
/// 负责：
/// 1. 收集机器/OS/SDK/Runtime/Git 提交号与工作区状态；
/// 2. 分层计量 Parse、CompileIL、CompileVM、HotExecute、VM Construct+Execute；
/// 3. 交替多轮采样，计算 Mean / Median / StdDev / Error(99.9% CI半宽) / Allocated / Gen0-1-2；
/// 4. 每次运行强制校验结果值，不支持或失败项显式标记而不静默跳过；
/// 5. 导出原始 JSON 与 Markdown 报告到指定产物目录。
/// </summary>
public static class CrossModeBaselineRunner
{
    private const double Z999 = 3.2905267314919255;

    public sealed record Options(
        string OutputDirectory,
        string? Filter = null,
        int WarmupIterations = 2,
        int MeasureIterations = 7,
        string Label = "baseline",
        IReadOnlyList<CrossModeScenario>? Scenarios = null);

    public sealed record EnvironmentMetadata(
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

    public sealed record SamplePoint(
        double ElapsedMs,
        long AllocatedBytes,
        int Gen0,
        int Gen1,
        int Gen2);

    public sealed record MetricSummary(
        string Backend,
        string Phase,
        bool Supported,
        string? ErrorMessage,
        int SampleCount,
        double MeanMs,
        double MedianMs,
        double StdDevMs,
        double Error999Ms,
        double CvPercent,
        double MeanAllocatedBytes,
        double MedianAllocatedBytes,
        double? ThroughputOpsPerSec,
        double? BytesPerOp,
        int TotalGen0,
        int TotalGen1,
        int TotalGen2,
        IReadOnlyList<SamplePoint> Samples);

    public sealed record ScenarioReport(
        string Name,
        string Category,
        int OperationsCount,
        string OperationUnit,
        long ExpectedResult,
        IReadOnlyList<MetricSummary> CompilePhases,
        IReadOnlyList<MetricSummary> ExecutePhases);

    public sealed record BaselineReport(
        string Label,
        EnvironmentMetadata Environment,
        int WarmupIterations,
        int MeasureIterations,
        string ErrorDefinition,
        IReadOnlyList<ScenarioReport> Scenarios)
    {
        public int FailedMetricCount => Scenarios.Sum(static s =>
            s.CompilePhases.Count(static m => !m.Supported) +
            s.ExecutePhases.Count(static m => !m.Supported));

        public bool HasFailures => FailedMetricCount > 0;
    }

    public static (string MarkdownPath, string JsonPath, BaselineReport Report) Run(Options options)
    {
        Directory.CreateDirectory(options.OutputDirectory);

        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        var host = builder.Build();
        host.InstallAsDefault();

        Compiler.Compiler.CurrentLogLevel = Compiler.Compiler.LogLevel.Error;
        Compiler.Compiler.IlVerificationEnabled = false;

        var scenarios = (options.Scenarios ?? CrossModeScenarioCatalog.GetCoreScenarios())
            .Where(s => string.IsNullOrWhiteSpace(options.Filter) ||
                        s.Name.Contains(options.Filter, StringComparison.OrdinalIgnoreCase) ||
                        s.Category.Contains(options.Filter, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (scenarios.Length == 0)
        {
            throw new InvalidOperationException($"过滤条件 '{options.Filter}' 未匹配到任何三端对照场景。");
        }

        var env = CollectEnvironmentMetadata();
        var scenarioReports = new List<ScenarioReport>(scenarios.Length);

        foreach (var scenario in scenarios)
        {
            Console.WriteLine($"[CrossMode] 正在测量: {scenario.Name} ({scenario.OperationsCount} {scenario.OperationUnit})...");
            scenarioReports.Add(MeasureScenario(host, scenario, options));
        }

        var report = new BaselineReport(
            Label: options.Label,
            Environment: env,
            WarmupIterations: options.WarmupIterations,
            MeasureIterations: options.MeasureIterations,
            ErrorDefinition: "99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))",
            Scenarios: scenarioReports);

        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var safeLabel = string.Concat(options.Label.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        var jsonPath = Path.Combine(options.OutputDirectory, $"cross_mode_{safeLabel}_{timestamp}.json");
        var mdPath = Path.Combine(options.OutputDirectory, $"cross_mode_{safeLabel}_{timestamp}.md");

        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(jsonPath, json, Encoding.UTF8);
        File.WriteAllText(mdPath, BuildMarkdown(report), Encoding.UTF8);

        return (mdPath, jsonPath, report);
    }

    private static ScenarioReport MeasureScenario(Old8Host host, CrossModeScenario scenario, Options options)
    {
        // 1) 编译层测量（Parse / CompileVM / CompileIL）
        var parseMetric = MeasureSinglePhase(
            "Frontend",
            "ParseAST",
            options.WarmupIterations,
            options.MeasureIterations,
            opsCount: null,
            () =>
            {
                var interp = host.CreateInterpreter();
                var ast = interp.Build(scenario.SourceCode);
                if (ast.Count == 0)
                {
                    throw new InvalidOperationException("AST 为空");
                }
            });

        var parsedAst = host.CreateInterpreter().Build(scenario.SourceCode);

        var compileVmMetric = MeasureSinglePhase(
            "VM",
            "CompileBytecode",
            options.WarmupIterations,
            options.MeasureIterations,
            opsCount: null,
            () =>
            {
                var compiler = host.CreateBytecodeCompiler();
                var bc = compiler.Compile(parsedAst);
                if (bc.Functions.Count == 0)
                {
                    throw new InvalidOperationException("字节码函数表为空");
                }
            });

        // 修正口径：CompileIL 使用预解析 AST，计时外创建隔离的 LangInterpreter，与 CompileBytecode 保持对称
        LangInterpreter? compileIlInterp = null;
        var compileIlMetric = MeasureSinglePhase(
            "IL",
            "CompileIL",
            options.WarmupIterations,
            options.MeasureIterations,
            opsCount: null,
            action: () =>
            {
                var action = Compiler.Compiler.Compile(parsedAst, $"{scenario.Name}.old8", compileIlInterp!);
                if (action is null)
                {
                    throw new InvalidOperationException("IL 委托为空");
                }
            },
            setupPerIteration: () =>
            {
                compileIlInterp = host.CreateInterpreter();
            });

        // 2) 准备热执行产物
        var bytecode = host.CreateBytecodeCompiler().Compile(parsedAst);

        LangInterpreter? ilInterpHot = null;
        Action? ilActionHot;
        string? ilError = null;
        try
        {
            ilInterpHot = host.CreateInterpreter();
            var ilAst = ilInterpHot.Build(scenario.SourceCode);
            ilActionHot = Compiler.Compiler.Compile(ilAst, $"{scenario.Name}.old8", ilInterpHot);
            ilActionHot();
            var check = CrossModeScenarioCatalog.ConvertToInt64(ilInterpHot.Manager.GetValue(new LangId(scenario.ResultVariable)));
            AssertExpected(scenario, "IL", check);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) {
            ilError = $"{ex.GetType().Name}: {ex.Message}";
            ilActionHot = null;
        }

        string? vmError = null;
        try
        {
            var vmCheck = host.CreateVirtualMachine(bytecode);
            vmCheck.Execute();
            AssertExpected(scenario, "VM", CrossModeScenarioCatalog.ConvertToInt64(vmCheck.GetGlobalVariable(scenario.ResultVariable)));
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            vmError = $"{ex.GetType().Name}: {ex.Message}";
        }

        string? interpError = null;
        try
        {
            var interpCheck = host.CreateInterpreter();
            parsedAst.Run(interpCheck.Manager);
            AssertExpected(scenario, "Interpreter", CrossModeScenarioCatalog.ConvertToInt64(interpCheck.Manager.GetValue(new LangId(scenario.ResultVariable))));
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) {
            interpError = $"{ex.GetType().Name}: {ex.Message}";
        }

        AssertExpected(scenario, "CSharp", scenario.CSharpBaseline());
        if (scenario.CSharpDynamicBaseline is not null)
        {
            AssertExpected(scenario, "CSharpDynamic", scenario.CSharpDynamicBaseline());
        }

        // 3) 交替多轮热执行采样（降低温度/系统波动偏差）
        var csharpSamples = new List<SamplePoint>(options.MeasureIterations);
        var csharpDynamicSamples = scenario.CSharpDynamicBaseline is not null
            ? new List<SamplePoint>(options.MeasureIterations)
            : null;
        var ilSamples = new List<SamplePoint>(options.MeasureIterations);
        var vmHotSamples = new List<SamplePoint>(options.MeasureIterations);
        var vmConstructSamples = new List<SamplePoint>(options.MeasureIterations);
        var interpSamples = new List<SamplePoint>(options.MeasureIterations);

        // 预热
        for (int w = 0; w < options.WarmupIterations; w++)
        {
            AssertExpected(scenario, "CSharp", scenario.CSharpBaseline());
            if (scenario.CSharpDynamicBaseline is not null)
            {
                AssertExpected(scenario, "CSharpDynamic", scenario.CSharpDynamicBaseline());
            }

            if (ilActionHot is not null && ilInterpHot is not null)
            {
                ilActionHot();
                AssertExpected(scenario, "IL", CrossModeScenarioCatalog.ConvertToInt64(ilInterpHot.Manager.GetValue(new LangId(scenario.ResultVariable))));
            }

            if (vmError is null)
            {
                var vm = host.CreateVirtualMachine(bytecode);
                vm.Execute();
                AssertExpected(scenario, "VM", CrossModeScenarioCatalog.ConvertToInt64(vm.GetGlobalVariable(scenario.ResultVariable)));
            }

            if (interpError is null)
            {
                var interp = host.CreateInterpreter();
                parsedAst.Run(interp.Manager);
                AssertExpected(scenario, "Interpreter", CrossModeScenarioCatalog.ConvertToInt64(interp.Manager.GetValue(new LangId(scenario.ResultVariable))));
            }
        }

        // 交替测量
        for (int i = 0; i < options.MeasureIterations; i++)
        {
            csharpSamples.Add(MeasureOnce(() =>
            {
                var r = scenario.CSharpBaseline();
                AssertExpected(scenario, "CSharp", r);
            }));

            if (scenario.CSharpDynamicBaseline is not null && csharpDynamicSamples is not null)
            {
                csharpDynamicSamples.Add(MeasureOnce(() =>
                {
                    var r = scenario.CSharpDynamicBaseline();
                    AssertExpected(scenario, "CSharpDynamic", r);
                }));
            }

            if (ilActionHot is not null && ilInterpHot is not null)
            {
                ilSamples.Add(MeasureOnce(() =>
                {
                    ilActionHot();
                    var r = CrossModeScenarioCatalog.ConvertToInt64(ilInterpHot.Manager.GetValue(new LangId(scenario.ResultVariable)));
                    AssertExpected(scenario, "IL", r);
                }));
            }

            if (vmError is null)
            {
                // VM Hot: 计时外构造 VM，计时内仅执行 + 读结果
                var vmHot = host.CreateVirtualMachine(bytecode);
                vmHotSamples.Add(MeasureOnce(() =>
                {
                    vmHot.Execute();
                    var r = CrossModeScenarioCatalog.ConvertToInt64(vmHot.GetGlobalVariable(scenario.ResultVariable));
                    AssertExpected(scenario, "VM_Hot", r);
                }));

                // VM Construct + Execute: 计时内构造并执行
                vmConstructSamples.Add(MeasureOnce(() =>
                {
                    var vm = host.CreateVirtualMachine(bytecode);
                    vm.Execute();
                    var r = CrossModeScenarioCatalog.ConvertToInt64(vm.GetGlobalVariable(scenario.ResultVariable));
                    AssertExpected(scenario, "VM_ConstructAndExec", r);
                }));
            }

            if (interpError is null)
            {
                interpSamples.Add(MeasureOnce(() =>
                {
                    var interp = host.CreateInterpreter();
                    parsedAst.Run(interp.Manager);
                    var r = CrossModeScenarioCatalog.ConvertToInt64(interp.Manager.GetValue(new LangId(scenario.ResultVariable)));
                    AssertExpected(scenario, "Interpreter", r);
                }));
            }
        }

        var executeMetrics = new List<MetricSummary>
        {
            Summarize("CSharp", "HotExecute", supported: true, errorMessage: null, csharpSamples, scenario.OperationsCount),
        };
        if (csharpDynamicSamples is not null)
        {
            executeMetrics.Add(Summarize("CSharpDynamic", "HotExecute", supported: true, errorMessage: null, csharpDynamicSamples, scenario.OperationsCount));
        }
        executeMetrics.AddRange([
            ilError is null
                ? Summarize("IL", "HotExecute", supported: true, errorMessage: null, ilSamples, scenario.OperationsCount)
                : Unsupported("IL", "HotExecute", ilError),
            vmError is null
                ? Summarize("VM", "HotExecute", supported: true, errorMessage: null, vmHotSamples, scenario.OperationsCount)
                : Unsupported("VM", "HotExecute", vmError),
            vmError is null
                ? Summarize("VM", "ConstructAndExecute", supported: true, errorMessage: null, vmConstructSamples, scenario.OperationsCount)
                : Unsupported("VM", "ConstructAndExecute", vmError),
            interpError is null
                ? Summarize("Interpreter", "HotExecute", supported: true, errorMessage: null, interpSamples, scenario.OperationsCount)
                : Unsupported("Interpreter", "HotExecute", interpError)
        ]);

        return new ScenarioReport(
            Name: scenario.Name,
            Category: scenario.Category,
            OperationsCount: scenario.OperationsCount,
            OperationUnit: scenario.OperationUnit,
            ExpectedResult: scenario.ExpectedResult,
            CompilePhases: [parseMetric, compileVmMetric, compileIlMetric],
            ExecutePhases: executeMetrics);
    }

    private static MetricSummary MeasureSinglePhase(
        string backend,
        string phase,
        int warmup,
        int iterations,
        int? opsCount,
        Action action,
        Action? setupPerIteration = null)
    {
        try
        {
            for (int w = 0; w < warmup; w++)
            {
                setupPerIteration?.Invoke();
                action();
            }

            var samples = new List<SamplePoint>(iterations);
            for (int i = 0; i < iterations; i++)
            {
                setupPerIteration?.Invoke();
                samples.Add(MeasureOnce(action));
            }

            return Summarize(backend, phase, supported: true, errorMessage: null, samples, opsCount);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) {
            return Unsupported(backend, phase, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static SamplePoint MeasureOnce(Action action)
    {
        var gc0Before = GC.CollectionCount(0);
        var gc1Before = GC.CollectionCount(1);
        var gc2Before = GC.CollectionCount(2);
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();

        action();

        sw.Stop();
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        return new SamplePoint(
            ElapsedMs: sw.Elapsed.TotalMilliseconds,
            AllocatedBytes: Math.Max(0, allocAfter - allocBefore),
            Gen0: GC.CollectionCount(0) - gc0Before,
            Gen1: GC.CollectionCount(1) - gc1Before,
            Gen2: GC.CollectionCount(2) - gc2Before);
    }

    private static MetricSummary Summarize(
        string backend,
        string phase,
        bool supported,
        string? errorMessage,
        IReadOnlyList<SamplePoint> samples,
        int? opsCount)
    {
        var times = samples.Select(static s => s.ElapsedMs).OrderBy(static x => x).ToArray();
        var allocs = samples.Select(static s => (double)s.AllocatedBytes).OrderBy(static x => x).ToArray();

        double mean = times.Length > 0 ? times.Average() : 0;
        double median = Median(times);
        double stdDev = StdDev(times, mean);
        double error999 = times.Length > 0 ? Z999 * stdDev / Math.Sqrt(times.Length) : 0;
        double cv = mean > 0 ? (stdDev / mean) * 100.0 : 0;

        double meanAlloc = allocs.Length > 0 ? allocs.Average() : 0;
        double medianAlloc = Median(allocs);

        double? throughput = opsCount.HasValue && median > 0
            ? opsCount.Value / (median / 1000.0)
            : null;
        double? bytesPerOp = opsCount.HasValue && opsCount.Value > 0
            ? medianAlloc / opsCount.Value
            : null;

        return new MetricSummary(
            Backend: backend,
            Phase: phase,
            Supported: supported,
            ErrorMessage: errorMessage,
            SampleCount: samples.Count,
            MeanMs: mean,
            MedianMs: median,
            StdDevMs: stdDev,
            Error999Ms: error999,
            CvPercent: cv,
            MeanAllocatedBytes: meanAlloc,
            MedianAllocatedBytes: medianAlloc,
            ThroughputOpsPerSec: throughput,
            BytesPerOp: bytesPerOp,
            TotalGen0: samples.Sum(static s => s.Gen0),
            TotalGen1: samples.Sum(static s => s.Gen1),
            TotalGen2: samples.Sum(static s => s.Gen2),
            Samples: samples);
    }

    private static MetricSummary Unsupported(string backend, string phase, string error) =>
        new(
            Backend: backend,
            Phase: phase,
            Supported: false,
            ErrorMessage: error,
            SampleCount: 0,
            MeanMs: 0,
            MedianMs: 0,
            StdDevMs: 0,
            Error999Ms: 0,
            CvPercent: 0,
            MeanAllocatedBytes: 0,
            MedianAllocatedBytes: 0,
            ThroughputOpsPerSec: null,
            BytesPerOp: null,
            TotalGen0: 0,
            TotalGen1: 0,
            TotalGen2: 0,
            Samples: []);

    private static void AssertExpected(CrossModeScenario scenario, string backend, long actual)
    {
        if (actual != scenario.ExpectedResult)
        {
            throw new InvalidOperationException(
                $"[{scenario.Name}][{backend}] 校验失败: 期望 {scenario.ExpectedResult}, 实际 {actual}");
        }
    }

    private static double Median(double[] sorted)
    {
        if (sorted.Length == 0) return 0;
        int mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }

    private static double StdDev(double[] values, double mean)
    {
        if (values.Length <= 1) return 0;
        double sumSq = 0;
        foreach (var v in values)
        {
            double diff = v - mean;
            sumSq += diff * diff;
        }
        return Math.Sqrt(sumSq / (values.Length - 1));
    }

    private static EnvironmentMetadata CollectEnvironmentMetadata()
    {
#if DEBUG
        const string config = "Debug";
#else
        const string config = "Release";
#endif
        return new EnvironmentMetadata(
            GeneratedAtUtc: DateTime.UtcNow,
            GitCommit: RunProcessCapture("git", "rev-parse HEAD"),
            GitStatusShort: RunProcessCapture("git", "status --short"),
            Configuration: config,
            OsDescription: RuntimeInformation.OSDescription,
            OsArchitecture: RuntimeInformation.OSArchitecture.ToString(),
            ProcessArchitecture: RuntimeInformation.ProcessArchitecture.ToString(),
            ProcessorCount: Environment.ProcessorCount,
            FrameworkDescription: RuntimeInformation.FrameworkDescription,
            RuntimeVersion: Environment.Version.ToString(),
            CommandLine: Environment.CommandLine);
    }

    private static string RunProcessCapture(string fileName, string arguments)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (proc is null) return "unknown";
            var output = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit(3000);
            return string.IsNullOrEmpty(output) ? "(clean)" : output;
        }
        catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) {
            return "unknown";
        }
    }

    private static string BuildMarkdown(BaselineReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Old8Lang 三端与 C# 性能基线报告（{report.Label}）");
        sb.AppendLine();
        sb.AppendLine("## 环境信息");
        sb.AppendLine($"- 生成时间 (UTC): `{report.Environment.GeneratedAtUtc:O}`");
        sb.AppendLine($"- Git Commit: `{report.Environment.GitCommit}`");
        sb.AppendLine($"- 工作区状态: `{(report.Environment.GitStatusShort == "(clean)" ? "clean" : report.Environment.GitStatusShort.Replace("\n", "; "))}`");
        sb.AppendLine($"- 构建配置: `{report.Environment.Configuration}`");
        sb.AppendLine($"- OS / 架构: `{report.Environment.OsDescription}` (`{report.Environment.ProcessArchitecture}`, `{report.Environment.ProcessorCount}` 核)");
        sb.AppendLine($"- 运行时: `{report.Environment.FrameworkDescription}`");
        sb.AppendLine($"- 采样配置: Warmup=`{report.WarmupIterations}`, Iterations=`{report.MeasureIterations}`, Error 定义=`{report.ErrorDefinition}`");
        sb.AppendLine();

        sb.AppendLine("## 1. 热执行汇总（HotExecute & VM Construct+Execute）");
        sb.AppendLine();
        sb.AppendLine("| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |");
        sb.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|");

        foreach (var sc in report.Scenarios)
        {
            foreach (var m in sc.ExecutePhases)
            {
                if (!m.Supported)
                {
                    sb.AppendLine($"| {sc.Name} | {m.Backend}.{m.Phase} | - | - | - | - | - | - | - | - | UNSUPPORTED: {m.ErrorMessage?.Replace("|", "/")} |");
                }
                else
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, 
                        $"| {sc.Name} | {m.Backend}.{m.Phase} | {m.MeanMs:F3} | {m.MedianMs:F3} | {m.StdDevMs:F3} | {m.Error999Ms:F3} | {m.CvPercent:F1}% | {m.MedianAllocatedBytes:N0} | {(m.BytesPerOp?.ToString("F2", CultureInfo.InvariantCulture) ?? "-")} | {m.TotalGen0}/{m.TotalGen1}/{m.TotalGen2} | OK |");
                }
            }
        }

        sb.AppendLine();
        sb.AppendLine("## 2. 解析与编译阶段耗时（CompilePhases）");
        sb.AppendLine();
        sb.AppendLine("| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |");
        sb.AppendLine("|---|---|---:|---:|---:|---:|---|");

        foreach (var sc in report.Scenarios)
        {
            foreach (var m in sc.CompilePhases)
            {
                if (!m.Supported)
                {
                    sb.AppendLine($"| {sc.Name} | {m.Backend}.{m.Phase} | - | - | - | - | UNSUPPORTED: {m.ErrorMessage?.Replace("|", "/")} |");
                }
                else
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, 
                        $"| {sc.Name} | {m.Backend}.{m.Phase} | {m.MeanMs:F3} | {m.MedianMs:F3} | {m.StdDevMs:F3} | {m.MedianAllocatedBytes:N0} | OK |");
                }
            }
        }

        return sb.ToString();
    }
}
