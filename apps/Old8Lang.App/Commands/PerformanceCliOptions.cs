using System.Diagnostics;
using System.Text;
using Old8Lang.Profiler;
using System.Globalization;

namespace Old8Lang.App.Commands;

/// <summary>
/// 三个执行模式与 profile 子命令共用的性能参数：<c>--perf</c>、<c>--perf-detailed</c>、<c>--perf-output</c>。
/// </summary>
internal sealed class PerformanceCliOptions
{
    /// <summary><c>--perf-output</c> 缺少取值时的说明，三个执行模式共用</summary>
    public const string OutputFileHint = "一个报告文件路径";

    public bool Requested { get; private init; }
    public bool Detailed { get; private init; }
    public string? OutputFile { get; private init; }

    public static PerformanceCliOptions Parse(string[] args, int startIndex = 0)
    {
        var requested = false;
        var detailed = false;
        string? outputFile = null;

        for (var i = startIndex; i < args.Length; i++)
        {
            if (args[i] == "--") break;
            switch (args[i])
            {
                case "--perf":
                    requested = true;
                    break;
                case "--perf-detailed":
                    requested = true;
                    detailed = true;
                    break;
                case "--perf-output":
                    requested = true;
                    outputFile = CliOptionValue.Require(args, ref i, OutputFileHint);
                    break;
            }
        }

        return new PerformanceCliOptions
        {
            Requested = requested,
            Detailed = detailed,
            OutputFile = outputFile
        };
    }

    public PerformanceMonitorConfig CreateConfig() => new()
    {
        Enabled = true,
        DetailedMonitoring = Detailed,
        EnableMemoryTracking = true,
        EnableCacheTracking = true
    };

    public string Format(PerformanceMetrics metrics, PerformanceReporter reporter)
    {
        var extension = Path.GetExtension(OutputFile ?? string.Empty).ToLowerInvariant();
        return extension switch
        {
            ".json" => reporter.GenerateJsonReport(metrics),
            ".csv" => reporter.GenerateCsvReport(metrics),
            ".md" or ".markdown" => reporter.GenerateMarkdownReport(metrics),
            _ => reporter.GenerateTextReport(metrics)
        };
    }

    public ReportFormat ToReportFormat()
    {
        var extension = Path.GetExtension(OutputFile ?? string.Empty).ToLowerInvariant();
        return extension switch
        {
            ".json" => ReportFormat.Json,
            ".csv" => ReportFormat.Csv,
            ".md" or ".markdown" => ReportFormat.Markdown,
            ".html" => ReportFormat.Html,
            _ => ReportFormat.Text
        };
    }
}

/// <summary>
/// 性能报告的运行时内存段与统一输出落盘。
/// </summary>
internal static class PerformanceReportWriter
{
    public static string BuildRuntimeMemorySection()
    {
        var gcInfo = GC.GetGCMemoryInfo();
        using var process = Process.GetCurrentProcess();

        var sb = new StringBuilder();
        sb.AppendLine("--- 运行时内存 ---");
        sb.AppendLine(CultureInfo.InvariantCulture, $"托管堆大小:   {GC.GetTotalMemory(forceFullCollection: false) / 1024.0 / 1024.0:F2} MB");
        sb.AppendLine(CultureInfo.InvariantCulture, $"累计分配:     {GC.GetTotalAllocatedBytes(precise: false) / 1024.0 / 1024.0:F2} MB");
        sb.AppendLine(CultureInfo.InvariantCulture, $"GC 堆大小:    {gcInfo.HeapSizeBytes / 1024.0 / 1024.0:F2} MB");
        sb.AppendLine(CultureInfo.InvariantCulture, $"工作集:       {process.WorkingSet64 / 1024.0 / 1024.0:F2} MB");
        sb.AppendLine($"GC 次数:      Gen0={GC.CollectionCount(0)}, Gen1={GC.CollectionCount(1)}, Gen2={GC.CollectionCount(2)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"GC 暂停占比:  {gcInfo.PauseTimePercentage:F2}%");
        return sb.ToString();
    }

    public static void Write(string content, string? outputFile)
    {
        if (string.IsNullOrWhiteSpace(outputFile))
        {
            ExecutionOutput.WriteLine(content);
            return;
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(outputFile));
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(outputFile, content, new UTF8Encoding(false));
        ExecutionOutput.WriteLine($"性能报告已保存到: {Path.GetFullPath(outputFile)}");
    }
}
