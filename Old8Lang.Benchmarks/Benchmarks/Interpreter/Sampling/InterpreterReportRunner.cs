using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Benchmarks.Benchmarks.Interpreter.Sampling;

/// <summary>
/// --interpreter-report 入口：S0 真实子进程，S1–S5 独立采样子进程 + 原始样本文件 + 严格汇总。
/// </summary>
public static class InterpreterReportRunner
{
    private const string ChildSwitch = "--child";
    private const int S0TimeoutMs = 60_000;
    private const int ChildTimeoutMs = 600_000;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static int Run(string[] args)
    {
        if (args.Length > 0 && args[0] == ChildSwitch)
        {
            return RunChild(args[1..]);
        }

        if (!InterpreterReportOptionsParser.TryParse(args, out var options, out var error))
        {
            Console.Error.WriteLine($"[InterpreterReport] 参数错误：{error}");
            return 2;
        }

        try
        {
            return RunParent(options!, args);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            Console.Error.WriteLine($"[InterpreterReport] 失败：{exception.GetType().Name}: {exception.Message}");
            return 1;
        }
    }

    private static int RunParent(InterpreterReportOptions options, string[] originalArgs)
    {
        var selected = InterpreterSamplingCatalog.All.Where(entry => Matches(options.Filter, entry)).ToList();
        if (selected.Count == 0)
        {
            Console.Error.WriteLine($"[InterpreterReport] 过滤条件 '{options.Filter}' 未匹配到任何解释器场景。");
            return 1;
        }

        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var safeLabel = InterpreterReportOptionsParser.SafeLabel(options.Label);
        var outputRoot = Path.GetFullPath(options.OutputDirectory);
        var rawDirectory = Path.Combine(outputRoot, "raw");
        var logDirectory = Path.Combine(outputRoot, "logs");
        Directory.CreateDirectory(rawDirectory);
        Directory.CreateDirectory(logDirectory);

        string? appAssembly = null;
        string? appError = null;
        if (selected.Any(static entry => entry.Stage == "S0"))
        {
            appAssembly = InterpreterAppLocator.FindAppAssembly(out appError);
            if (appAssembly is null)
            {
                Console.Error.WriteLine($"[InterpreterReport] S0 依赖缺失：{appError}");
                return 1;
            }
        }

        var expectedGroups = new List<InterpreterExpectedGroup>();
        var captures = new List<InterpreterProcessCapture>();
        var rawFiles = new List<string>();
        var loadErrors = new List<string>();
        var outputText = new StringBuilder();
        try
        {
            foreach (var entry in selected)
            {
                if (entry.Stage == "S0")
                {
                    var s0Result = RunS0Group(entry, options, outputRoot, rawDirectory, timestamp, safeLabel,
                        appAssembly!, captures, rawFiles, outputText);
                    expectedGroups.Add(new InterpreterExpectedGroup(
                        entry.Stage, entry.Scenario, entry.Probe.SourceId, options.Rounds, 1, 0));
                    if (s0Result is not null)
                    {
                        loadErrors.Add(s0Result);
                    }

                    continue;
                }

                expectedGroups.Add(new InterpreterExpectedGroup(
                    entry.Stage,
                    entry.Scenario,
                    entry.Probe.SourceId,
                    InterpreterSamplingCatalog.DefaultProcessCount,
                    options.Rounds,
                    options.Warmup));
                RunSamplingGroup(entry, options, rawDirectory, logDirectory, timestamp, safeLabel,
                    captures, rawFiles, loadErrors, outputText);
            }
        }
        finally
        {
            if (outputText.Length > 0)
            {
                File.WriteAllText(
                    Path.Combine(logDirectory, $"run-{safeLabel}-{timestamp}.log"),
                    outputText.ToString());
            }
        }

        var environment = CollectEnvironment();
        var parameters = new InterpreterReportParameters(
            options.Warmup,
            options.Rounds,
            InterpreterSamplingCatalog.DefaultProcessCount,
            selected.Any(static entry => entry.Stage == "S0") ? options.Rounds : 0,
            options.Filter,
            options.Label,
            options.LockedBatch);
        var aggregation = InterpreterReportAggregator.Aggregate(
            captures, expectedGroups, loadErrors, rawFiles, options.Label, environment, parameters);
        if (!aggregation.IsValid || aggregation.Report is null)
        {
            var invalidPath = Path.Combine(outputRoot, $"interpreter_report_{safeLabel}_{timestamp}.invalid.json");
            File.WriteAllText(invalidPath, JsonSerializer.Serialize(new
            {
                Label = options.Label,
                options.Filter,
                GeneratedAtUtc = DateTime.UtcNow,
                Errors = aggregation.Errors,
                RawFiles = rawFiles
            }, JsonOptions));
            Console.Error.WriteLine($"[InterpreterReport] 汇总被拒绝，未生成有效结论（{aggregation.Errors.Count} 项）：");
            foreach (var item in aggregation.Errors)
            {
                Console.Error.WriteLine($"  - {item}");
            }

            Console.Error.WriteLine($"[InterpreterReport] 失败详情：{invalidPath}");
            return 1;
        }

        var report = aggregation.Report;
        var jsonPath = Path.Combine(outputRoot, $"interpreter_report_{safeLabel}_{timestamp}.json");
        var mdPath = Path.Combine(outputRoot, $"interpreter_report_{safeLabel}_{timestamp}.md");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, JsonOptions), Encoding.UTF8);
        File.WriteAllText(mdPath, BuildMarkdown(report), Encoding.UTF8);
        Console.WriteLine($"解释器分阶段 Markdown 报告: {mdPath}");
        Console.WriteLine($"解释器分阶段 JSON 报告: {jsonPath}");
        Console.WriteLine($"原始样本目录: {rawDirectory}");
        Console.WriteLine($"命令行参数: {string.Join(' ', originalArgs)}");
        return 0;
    }

    private static string? RunS0Group(
        InterpreterSamplingScenario entry,
        InterpreterReportOptions options,
        string outputRoot,
        string rawDirectory,
        string timestamp,
        string safeLabel,
        string appAssembly,
        List<InterpreterProcessCapture> captures,
        List<string> rawFiles,
        StringBuilder outputText)
    {
        var scriptDirectory = Path.Combine(outputRoot, "scripts");
        Directory.CreateDirectory(scriptDirectory);
        var scriptPath = Path.Combine(scriptDirectory, "printline_42.old8");
        File.WriteAllText(scriptPath, "PrintLine(42)\n", new UTF8Encoding(false));
        var launchCount = options.Rounds;
        string? failure = null;
        for (var launch = 0; launch < launchCount; launch++)
        {
            var spec = new InterpreterSubprocessSpec(
                "dotnet",
                [appAssembly, "-f", scriptPath],
                Directory.GetCurrentDirectory(),
                S0TimeoutMs,
                entry.Probe.ExpectedResult);
            outputText.AppendLine($"[S0] 启动 {launch + 1}/{launchCount}: dotnet {appAssembly} -f {scriptPath}");
            var result = InterpreterSubprocessRunner.Run(spec);
            var actual = InterpreterSubprocessRunner.NormalizeLines(result.StandardOutput);
            var sample = new InterpreterSample(
                InterpreterSample.CurrentSchemaVersion,
                result.ProcessId,
                0,
                entry.Stage,
                entry.Scenario,
                entry.Probe.SourceId,
                result.ElapsedMs,
                null,
                entry.Probe.Operations,
                entry.Probe.ExpectedResult,
                actual,
                result.Error);
            var capture = new InterpreterProcessCapture(
                InterpreterSamplingCatalog.SchemaVersion,
                entry.Stage,
                entry.Scenario,
                entry.Probe.SourceId,
                launch,
                result.ProcessId,
                options.Label,
                0,
                1,
                1,
                0,
                true,
                false,
                "Stopwatch",
                RuntimeInformation.FrameworkDescription,
                RuntimeInformation.OSDescription,
                RuntimeInformation.ProcessArchitecture.ToString(),
                Environment.ProcessorCount,
                result.Error,
                [sample]);
            var rawPath = Path.Combine(rawDirectory,
                $"{safeLabel}-{timestamp}-{entry.Stage}-{entry.Scenario}-p{launch}.json");
            File.WriteAllText(rawPath, JsonSerializer.Serialize(capture, JsonOptions), Encoding.UTF8);
            captures.Add(capture);
            rawFiles.Add(rawPath);
            outputText.AppendLine(
                $"  pid={result.ProcessId} exit={result.ExitCode} elapsedMs={result.ElapsedMs:0.####} " +
                $"stdout='{actual}' stderr='{result.StandardError.Trim()}' error='{result.Error}'");
            if (!result.Succeeded)
            {
                failure = $"S0 子进程失败（第 {launch + 1} 次启动）：{result.Error}";
                break;
            }
        }

        return failure;
    }

    private static void RunSamplingGroup(
        InterpreterSamplingScenario entry,
        InterpreterReportOptions options,
        string rawDirectory,
        string logDirectory,
        string timestamp,
        string safeLabel,
        List<InterpreterProcessCapture> captures,
        List<string> rawFiles,
        List<string> loadErrors,
        StringBuilder outputText)
    {
        var metadata = InterpreterBatchResolver.Resolve(entry, options.Warmup, options.LockedBatch, out var batchError);
        if (metadata is null)
        {
            loadErrors.Add(batchError ?? $"{entry.Stage}/{entry.Scenario} 批量解析失败");
            return;
        }

        var assembly = typeof(InterpreterReportRunner).Assembly.Location;
        var safeScenario = string.Concat(entry.Scenario.Select(static c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        for (var processIndex = 0; processIndex < InterpreterSamplingCatalog.DefaultProcessCount; processIndex++)
        {
            var rawPath = Path.Combine(rawDirectory,
                $"{safeLabel}-{timestamp}-{entry.Stage}-{safeScenario}-p{processIndex}.json");
            var spec = new InterpreterSubprocessSpec(
                "dotnet",
                [
                    assembly, "--interpreter-report", ChildSwitch,
                    "--stage", entry.Stage,
                    "--scenario", entry.Scenario,
                    "--process-index", processIndex.ToString(CultureInfo.InvariantCulture),
                    "--warmup", options.Warmup.ToString(CultureInfo.InvariantCulture),
                    "--rounds", options.Rounds.ToString(CultureInfo.InvariantCulture),
                    "--batch", metadata.Batch.ToString(CultureInfo.InvariantCulture),
                    "--empty-overhead-ms", metadata.EmptyTimerOverheadMs.ToString("R", CultureInfo.InvariantCulture),
                    "--resolution-sufficient", metadata.ResolutionSufficient ? "true" : "false",
                    "--result", rawPath,
                    "--label", options.Label
                ],
                Directory.GetCurrentDirectory(),
                ChildTimeoutMs,
                null);
            outputText.AppendLine($"[{entry.Stage}] {entry.Scenario} 启动进程 {processIndex + 1}/5");
            var result = InterpreterSubprocessRunner.Run(spec);
            var prefix = Path.Combine(logDirectory,
                $"{safeLabel}-{timestamp}-{entry.Stage}-{safeScenario}-p{processIndex}");
            File.WriteAllText(prefix + ".stdout.log", result.StandardOutput);
            File.WriteAllText(prefix + ".stderr.log", result.StandardError);
            if (!result.Succeeded)
            {
                loadErrors.Add(
                    $"{entry.Stage}/{entry.Scenario} 进程 {processIndex} 失败：{result.Error}；stderr='{result.StandardError.Trim()}'");
                break;
            }

            if (!File.Exists(rawPath))
            {
                loadErrors.Add($"{entry.Stage}/{entry.Scenario} 进程 {processIndex} 未写出明细文件：{rawPath}");
                break;
            }

            try
            {
                var capture = JsonSerializer.Deserialize<InterpreterProcessCapture>(File.ReadAllText(rawPath));
                if (capture is null)
                {
                    loadErrors.Add($"{entry.Stage}/{entry.Scenario} 进程 {processIndex} 明细文件为空");
                    break;
                }

                captures.Add(capture);
                rawFiles.Add(rawPath);
            }
            catch (JsonException exception)
            {
                loadErrors.Add(
                    $"{entry.Stage}/{entry.Scenario} 进程 {processIndex} 明细文件解析失败：{exception.Message}");
                break;
            }
        }
    }

    private static bool Matches(string? filter, InterpreterSamplingScenario entry) =>
        filter is null ||
        entry.Scenario.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        entry.Category.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        entry.Stage.Equals(filter, StringComparison.OrdinalIgnoreCase);

    private static int RunChild(string[] args)
    {
        try
        {
            if (args.Length % 2 != 0)
            {
                Console.Error.WriteLine("[InterpreterReport][child] 参数必须成对出现");
                return 2;
            }

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var index = 0; index < args.Length; index += 2)
            {
                if (!values.TryAdd(args[index], args[index + 1]))
                {
                    Console.Error.WriteLine($"[InterpreterReport][child] 参数重复：{args[index]}");
                    return 2;
                }
            }

            var stage = Required(values, "--stage");
            var scenarioName = Required(values, "--scenario");
            var resultPath = Required(values, "--result");
            var label = values.GetValueOrDefault("--label", "baseline");
            var processIndex = Integer(values, "--process-index");
            var warmup = Integer(values, "--warmup");
            var rounds = Integer(values, "--rounds");
            var batch = IntegerRequired(values, "--batch");
            var emptyOverheadMs = DoubleRequired(values, "--empty-overhead-ms");
            var resolutionSufficient = BoolRequired(values, "--resolution-sufficient");
            if (processIndex < 0 || warmup < 0 || rounds <= 0 || batch <= 0 ||
                !double.IsFinite(emptyOverheadMs) || emptyOverheadMs < 0)
            {
                Console.Error.WriteLine("[InterpreterReport][child] 进程序号/预热/轮数/批量/空计时开销取值非法");
                return 2;
            }

            var entry = InterpreterSamplingCatalog.All.FirstOrDefault(item =>
                item.Stage == stage && item.Scenario == scenarioName);
            if (entry is null)
            {
                Console.Error.WriteLine($"[InterpreterReport][child] 未知场景 {stage}/{scenarioName}");
                return 2;
            }

            var capture = MeasureChild(
                entry.Probe, stage, processIndex, warmup, rounds, label, batch, emptyOverheadMs, resolutionSufficient);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(resultPath))!);
            File.WriteAllText(resultPath, JsonSerializer.Serialize(capture, JsonOptions), Encoding.UTF8);
            return capture.Error is null && capture.Samples.Count == rounds && capture.Samples.All(static s => s.Error is null)
                ? 0
                : 1;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            Console.Error.WriteLine($"[InterpreterReport][child] 失败：{exception.GetType().Name}: {exception.Message}");
            return 1;
        }
    }

    private static InterpreterProcessCapture MeasureChild(
        InterpreterProbeScenario probe,
        string stage,
        int processIndex,
        int warmup,
        int rounds,
        string label,
        int batch,
        double emptyTimerOverheadMs,
        bool resolutionSufficient)
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        var host = builder.Build();
        host.InstallAsDefault();
        var clock = new StopwatchSampleClock();
        var processId = Environment.ProcessId;
        ReusedAstSamplingProbe? reuseProbe = stage == "S4"
            ? ReusedAstSamplingProbe.Create(host, probe, warmupRounds: 1)
            : null;
        try
        {
            var samples = new List<InterpreterSample>(rounds);
            string? failure = null;
            for (var round = -warmup; round < rounds; round++)
            {
                var sample = InterpreterSamplingProbeExecutor.Run(
                    stage, host, probe, reuseProbe, clock, batch, processId, round >= 0 ? round : -1);
                if (sample.Error is not null)
                {
                    failure = $"轮次 {round} 失败：{sample.Error}";
                    break;
                }

                if (round >= 0)
                {
                    samples.Add(sample);
                }
            }

            return new InterpreterProcessCapture(
                InterpreterSamplingCatalog.SchemaVersion,
                stage,
                probe.Name,
                probe.SourceId,
                processIndex,
                processId,
                label,
                warmup,
                rounds,
                batch,
                emptyTimerOverheadMs,
                resolutionSufficient,
                true,
                "Stopwatch",
                RuntimeInformation.FrameworkDescription,
                RuntimeInformation.OSDescription,
                RuntimeInformation.ProcessArchitecture.ToString(),
                Environment.ProcessorCount,
                failure,
                samples);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            return new InterpreterProcessCapture(
                InterpreterSamplingCatalog.SchemaVersion,
                stage,
                probe.Name,
                probe.SourceId,
                processIndex,
                processId,
                label,
                warmup,
                rounds,
                batch,
                emptyTimerOverheadMs,
                resolutionSufficient,
                true,
                "Stopwatch",
                RuntimeInformation.FrameworkDescription,
                RuntimeInformation.OSDescription,
                RuntimeInformation.ProcessArchitecture.ToString(),
                Environment.ProcessorCount,
                $"{exception.GetType().Name}: {exception.Message}",
                []);
        }
    }

    private static string Required(Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new ArgumentException($"缺少参数 {key}");

    private static int Integer(Dictionary<string, string> values, string key) =>
        int.Parse(values.GetValueOrDefault(key) ?? "0", CultureInfo.InvariantCulture);

    private static int IntegerRequired(Dictionary<string, string> values, string key) =>
        int.Parse(Required(values, key), NumberStyles.Integer, CultureInfo.InvariantCulture);

    private static double DoubleRequired(Dictionary<string, string> values, string key) =>
        double.Parse(Required(values, key), NumberStyles.Float, CultureInfo.InvariantCulture);

    private static bool BoolRequired(Dictionary<string, string> values, string key) =>
        Required(values, key) switch
        {
            "true" => true,
            "false" => false,
            var text => throw new ArgumentException($"参数 {key} 必须为 true/false：{text}")
        };

    private static string BuildMarkdown(InterpreterSamplingReport report)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"# 解释器分阶段基线 · {report.Label}").AppendLine();
        var s0Text = report.Parameters.S0LaunchCount > 0
            ? $"S0 {report.Parameters.S0LaunchCount} 次启动。"
            : "S0 未选择。";
        var batchText = report.Parameters.LockedBatch.HasValue
            ? $"锁定批量 {report.Parameters.LockedBatch.Value}。"
            : "批量由父进程预热后统一校准。";
        builder.AppendLine(
            $"生成时间（UTC）：{report.GeneratedAtUtc:O}；提交：{report.Environment.GitCommit}；" +
            $"环境：{report.Environment.OsDescription} {report.Environment.ProcessArchitecture}，" +
            $"{report.Environment.FrameworkDescription}；预热 {report.Parameters.Warmup} 轮，正式 {report.Parameters.Rounds} 轮，" +
            $"S1–S5 每场景 {report.Parameters.ProcessCount} 进程，{batchText}" + s0Text);
        builder.AppendLine();
        builder.AppendLine("| 阶段 | 场景 | 进程 | 样本 | 批量 | 中位数（报告单位） | MAD（报告单位） | 每操作 ms | 中位分配（字节） | 分配/操作 | 空计时开销 ms |");
        builder.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var summary in report.Summaries)
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"| {summary.Stage} | {summary.Scenario} | {summary.ProcessCount} | {summary.SampleCount} | {summary.Batch} | " +
                $"{summary.ReportedMedian:0.####} {summary.ReportedUnit} | {summary.ReportedMad:0.####} | " +
                $"{summary.MedianPerOperationMs:0.######} | " +
                $"{(summary.MedianAllocatedBytes.HasValue ? summary.MedianAllocatedBytes.Value.ToString("0.#", CultureInfo.InvariantCulture) : "null")} | " +
                $"{(summary.MedianAllocatedBytesPerOperation.HasValue ? summary.MedianAllocatedBytesPerOperation.Value.ToString("0.###", CultureInfo.InvariantCulture) : "null")} | " +
                $"{summary.MedianEmptyTimerOverheadMs:0.####} |");
        }

        builder.AppendLine().AppendLine(
            "说明：S0 为 ms/进程，S1 为 μs/实例，S2 为 ms/源码，S3–S5 为总耗时 ms，六项不相加；" +
            "分配缺失写 null；失败/缺样本不会形成本报告。原始样本见 RawFiles。");
        return builder.ToString();
    }

    private static InterpreterReportEnvironment CollectEnvironment()
    {
#if DEBUG
        const string configuration = "Debug";
#else
        const string configuration = "Release";
#endif
        return new InterpreterReportEnvironment(
            DateTime.UtcNow,
            RunProcessCapture("git", "rev-parse HEAD"),
            RunProcessCapture("git", "status --short"),
            configuration,
            RuntimeInformation.OSDescription,
            RuntimeInformation.OSArchitecture.ToString(),
            RuntimeInformation.ProcessArchitecture.ToString(),
            Environment.ProcessorCount,
            RuntimeInformation.FrameworkDescription,
            Environment.Version.ToString(),
            Environment.CommandLine);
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
            if (proc is null)
            {
                return "unknown";
            }

            var output = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit(3000);
            return string.IsNullOrEmpty(output) ? "(clean)" : output;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            return "unknown";
        }
    }
}
