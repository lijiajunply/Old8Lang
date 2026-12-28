using System.Globalization;

namespace Old8Lang.Benchmarks.Benchmarks.Interpreter.Sampling;

public sealed record InterpreterReportOptions(
    string? Filter,
    int Warmup,
    int Rounds,
    string OutputDirectory,
    string Label,
    int? LockedBatch = null);

/// <summary>
/// --interpreter-report 参数解析与拒绝逻辑：未知参数、缺值、重复、非法数值、空标签/目录/过滤均拒绝。
/// 沿用 --filter/--warmup/--rounds/--out/--label 语义，默认按设计分进程。
/// </summary>
public static class InterpreterReportOptionsParser
{
    public const string DefaultOutputDirectory = "changes/2026-12-24-性能诊断与优化建议/artifacts";

    public static bool TryParse(
        IReadOnlyList<string>? args,
        out InterpreterReportOptions? options,
        out string? error)
    {
        options = null;
        error = null;
        if (args is null)
        {
            error = "--interpreter-report 参数不能为空指针";
            return false;
        }

        string? filter = null;
        string outputDirectory = DefaultOutputDirectory;
        var label = "baseline";
        var warmup = 5;
        var rounds = 15;
        int? lockedBatch = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < args.Count; index++)
        {
            var argument = args[index];
            if (argument is not ("--filter" or "--warmup" or "--rounds" or "--out" or "--label" or "--batch"))
            {
                error = $"未知参数：{argument}";
                return false;
            }

            if (!seen.Add(argument))
            {
                error = $"参数重复：{argument}";
                return false;
            }

            if (index + 1 >= args.Count)
            {
                error = $"参数缺少取值：{argument}";
                return false;
            }

            var value = args[++index];
            switch (argument)
            {
                case "--filter":
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        error = "--filter 不能为空";
                        return false;
                    }

                    filter = value;
                    break;
                case "--warmup":
                    if (!TryParseNonNegative(value, out warmup))
                    {
                        error = $"--warmup 必须为非负整数：{value}";
                        return false;
                    }

                    break;
                case "--rounds":
                    if (!TryParsePositive(value, out rounds))
                    {
                        error = $"--rounds 必须为正整数：{value}";
                        return false;
                    }

                    break;
                case "--out":
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        error = "--out 不能为空";
                        return false;
                    }

                    outputDirectory = value;
                    break;
                case "--label":
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        error = "--label 不能为空";
                        return false;
                    }

                    label = value;
                    break;
                case "--batch":
                    if (!TryParsePositive(value, out var parsedBatch))
                    {
                        error = $"--batch 必须为正整数：{value}";
                        return false;
                    }

                    lockedBatch = parsedBatch;
                    break;
            }
        }

        options = new InterpreterReportOptions(filter, warmup, rounds, outputDirectory, label, lockedBatch);
        return true;
    }

    public static string SafeLabel(string label) =>
        string.Concat(label.Select(static c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));

    private static bool TryParseNonNegative(string text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value >= 0;

    private static bool TryParsePositive(string text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value > 0;
}
