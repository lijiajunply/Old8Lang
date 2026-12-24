using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Old8Lang.Benchmarks.Benchmarks.VM.Tiering;

/// <summary>
/// 分层策略专用基准：每个（策略, 进程序号）使用独立子进程，策略按进程交替启动，
/// 原始样本写 JSON，汇总写 Markdown。
/// </summary>
internal static class VmTieringBenchmarkRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private sealed record Options(
        string[] Policies, string? Filter, int Processes, int Warmup, int Rounds, string Output, string? BaselineExe);

    public static int Run(string[] args)
    {
        var values = Parse(args);
        if (values.TryGetValue("--child", out var childPolicy))
        {
            return RunChild(childPolicy, values);
        }

        if (values.TryGetValue("--soak", out var soakMode))
        {
            return VmTieringSoakRunner.Run(
                soakMode, values.GetValueOrDefault("--policies", "adaptive"), Integer(values, "--seconds", 1_800),
                values.GetValueOrDefault("--out", Path.Combine("tests", "artifacts", "vm-tiering")));
        }

        var options = new Options(
            values.GetValueOrDefault("--policies", "eager").Split(',', StringSplitOptions.RemoveEmptyEntries),
            values.GetValueOrDefault("--filter"),
            Integer(values, "--processes", 3),
            Integer(values, "--warmup", 5),
            Integer(values, "--rounds", 21),
            values.GetValueOrDefault("--out", Path.Combine("tests", "artifacts", "vm-tiering")),
            values.GetValueOrDefault("--baseline"));
        Directory.CreateDirectory(options.Output);

        var samples = new List<VmTieringSamples>();
        for (var process = 0; process < options.Processes; process++)
        {
            foreach (var policy in options.Policies)
            {
                samples.AddRange(Launch(options, policy, process));
                Console.WriteLine($"进程 {process + 1}/{options.Processes} 策略 {policy} 完成");
            }
        }

        File.WriteAllText(Path.Combine(options.Output, "samples.json"), JsonSerializer.Serialize(samples, JsonOptions));
        var report = BuildReport(options, samples);
        File.WriteAllText(Path.Combine(options.Output, "summary.md"), report);
        Console.WriteLine(report);
        return 0;
    }

    private static int RunChild(string policy, Dictionary<string, string> values)
    {
        var filter = values.GetValueOrDefault("--filter");
        VmTieringSamples[] samples =
        [
            .. Select(filter).Select(scenario => VmTieringMeasurement.Measure(
                scenario, policy, Integer(values, "--process-index", 0),
                Integer(values, "--warmup", 5), Integer(values, "--rounds", 21),
                Integer(values, "--stable-warmup-calls", 0)))
        ];
        File.WriteAllText(values["--result"], JsonSerializer.Serialize(samples, JsonOptions));
        return 0;
    }

    /// <summary>
    /// 策略名 <c>baseline</c> 使用 <c>--baseline</c> 指向的旧版基准程序，按 eager 运行后改名，用于改动前后对照。
    /// </summary>
    private static VmTieringSamples[] Launch(Options options, string policy, int process)
    {
        var isBaseline = policy == "baseline";
        var assembly = isBaseline
            ? options.BaselineExe ?? throw new ArgumentException("baseline 策略需要 --baseline <dll>。")
            : typeof(VmTieringBenchmarkRunner).Assembly.Location;
        var resultPath = Path.GetFullPath(Path.Combine(options.Output, $"child-{policy}-{process}.json"));
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        string[] arguments =
        [
            assembly, "--vm-tiering", "--child", isBaseline ? "eager" : policy,
            "--process-index", Text(process), "--warmup", Text(options.Warmup), "--rounds", Text(options.Rounds),
            "--result", resultPath
        ];
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        if (options.Filter is not null)
        {
            start.ArgumentList.Add("--filter");
            start.ArgumentList.Add(options.Filter);
        }

        using var child = Process.Start(start) ?? throw new InvalidOperationException("无法启动测量子进程。");
        var error = child.StandardError.ReadToEndAsync();
        child.StandardOutput.ReadToEnd();
        child.WaitForExit();
        if (child.ExitCode != 0)
        {
            throw new InvalidOperationException($"策略 {policy} 的子进程失败：{error.Result}");
        }

        var samples = JsonSerializer.Deserialize<VmTieringSamples[]>(File.ReadAllText(resultPath)) ?? [];
        File.Delete(resultPath);
        return [.. samples.Select(sample => sample with { Policy = policy })];
    }

    private static string BuildReport(Options options, List<VmTieringSamples> samples)
    {
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture,
            $"环境：{RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture}，{RuntimeInformation.FrameworkDescription}；" +
            $"{options.Processes} 进程 × {options.Rounds} 轮，预热 {options.Warmup} 轮。单位 ms，括号内为进程间离散度。");
        AppendTable(report, "M1 新字节码首次", options, samples, sample => sample.M1FirstMs);
        AppendTable(report, "M2 同 VM 稳定段", options, samples, sample => sample.M2StableMs);
        AppendTable(report, "M3 跨 VM Execute", options, samples, sample => sample.M3ExecuteMs);
        AppendTable(report, "M3 构造加执行", options, samples, sample => sample.M3ConstructAndExecuteMs);
        AppendTable(report, "M2 每次调用分配（字节）", options, samples,
            sample => [.. sample.M2AllocatedBytes.Select(static bytes => (double)bytes)]);
        AppendTable(report, "同一 VM 累计编译耗时", options, samples, sample => [sample.CompileMs]);
        AppendSequence(report, options, samples);
        return report.ToString();
    }

    private static void AppendTable(
        StringBuilder report, string title, Options options, List<VmTieringSamples> samples,
        Func<VmTieringSamples, double[]> selector)
    {
        report.AppendLine().AppendLine($"### {title}").AppendLine();
        report.AppendLine("| 负载 | " + string.Join(" | ", options.Policies) + " |");
        report.AppendLine("|---|" + string.Concat(Enumerable.Repeat("---:|", options.Policies.Length)));
        foreach (var scenario in Select(options.Filter))
        {
            report.Append($"| {scenario.Name}{(scenario.Holdout ? "（保留）" : "")} |");
            foreach (var policy in options.Policies)
            {
                double[] medians =
                [
                    .. samples.Where(sample => sample.Scenario == scenario.Name && sample.Policy == policy)
                        .Select(sample => VmTieringStatistics.Median(selector(sample)))
                ];
                report.Append(CultureInfo.InvariantCulture,
                    $" {VmTieringStatistics.Median(medians):0.####} ({VmTieringStatistics.Spread(medians):P0}) |");
            }

            report.AppendLine();
        }
    }

    /// <summary>晋级序列：序号 n 表示目标函数的第 n 次进入（首次由顶层代码完成）。</summary>
    private static void AppendSequence(StringBuilder report, Options options, List<VmTieringSamples> samples)
    {
        int[] entries = [2, 3, 4, 41];
        report.AppendLine().AppendLine("### M2 晋级序列（各次进入耗时）").AppendLine();
        report.AppendLine("| 负载 | 策略 | " + string.Join(" | ", entries.Select(static entry => $"第 {entry} 次")) + " |");
        report.AppendLine("|---|---|" + string.Concat(Enumerable.Repeat("---:|", entries.Length)));
        foreach (var scenario in Select(options.Filter))
        {
            foreach (var policy in options.Policies)
            {
                var matching = samples.Where(sample => sample.Scenario == scenario.Name && sample.Policy == policy).ToArray();
                var cells = entries.Select(entry => VmTieringStatistics
                    .Median([.. matching.Select(sample => sample.M2SequenceMs[entry - 2])])
                    .ToString("0.####", CultureInfo.InvariantCulture));
                report.AppendLine($"| {scenario.Name} | {policy} | {string.Join(" | ", cells)} |");
            }
        }
    }

    private static IEnumerable<VmTieringScenario> Select(string? filter) =>
        VmTieringScenarioCatalog.All.Where(scenario =>
            filter is null || filter.Split(',').Any(part => scenario.Name.Contains(part, StringComparison.Ordinal)));

    private static Dictionary<string, string> Parse(string[] args)
    {
        if (args.Length % 2 != 0)
        {
            throw new ArgumentException("--vm-tiering 的参数必须成对出现。", nameof(args));
        }

        return args.Chunk(2).ToDictionary(static pair => pair[0], static pair => pair[1], StringComparer.Ordinal);
    }

    private static int Integer(Dictionary<string, string> values, string key, int fallback) =>
        values.TryGetValue(key, out var text) ? int.Parse(text, CultureInfo.InvariantCulture) : fallback;

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
