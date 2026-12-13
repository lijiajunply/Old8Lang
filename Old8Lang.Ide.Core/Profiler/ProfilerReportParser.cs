using System.Text.Json;
using System.Text.RegularExpressions;

namespace Old8Lang.Ide.Core.Profiler;

public sealed record MemorySampleDto(
    string Timestamp,
    long ManagedBytes,
    long AllocatedBytes);

public sealed record FunctionMetricDto(
    string FunctionName,
    long CallCount,
    double TotalTimeMs,
    double AverageTimeMs,
    double MinTimeMs,
    double MaxTimeMs,
    long AllocatedBytes);

public sealed record ObjectPoolMetricDto(
    string PoolName,
    string ObjectType,
    int PoolSize,
    int ActiveCount,
    int AvailableCount,
    long TotalAllocations,
    long TotalReturns)
{
    public double ReuseRate => TotalAllocations > 0
        ? Math.Clamp((double)TotalReturns / TotalAllocations * 100.0, 0, 100)
        : 0;
}

/// <summary>
/// 性能报告模型：使用可空数值明确区分“未采集”与真实零值，避免误导。
/// </summary>
public sealed record ProfileReportDto(
    string? StartTime,
    string? EndTime,
    double? ExecutionTimeMs,
    long? MemoryUsageBytes,
    long? TotalAllocatedBytes,
    long? PeakManagedHeapBytes,
    long? GcCollectionCount,
    long? FunctionCallCount,
    long? VariableLookupCount,
    long? LoopIterationCount,
    long? ObjectAllocationCount,
    double? CacheHitRate,
    IReadOnlyList<MemorySampleDto> MemoryHistory,
    IReadOnlyList<ObjectPoolMetricDto> ObjectPoolStats,
    IReadOnlyList<FunctionMetricDto> FunctionMetrics,
    string? SourceFilePath = null,
    string? SourceContentHash = null);

public static partial class ProfilerReportParser
{
    [GeneratedRegex(@"^\s*(?:func|class)\s+([A-Za-z_][\w]*)\b")]
    private static partial Regex FunctionDeclRegex();

    [GeneratedRegex(@"^\s*([A-Za-z_][\w]*)\s*<-\s*(?:async\s+)?func\b")]
    private static partial Regex FunctionAssignRegex();

    public static ProfileReportDto Parse(string json, string? sourceFilePath = null, string? sourceContentHash = null)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("性能报告不是有效的 JSON 对象。");
        }

        var memHistory = new List<MemorySampleDto>();
        if (TryGetPropertyIgnoreCase(root, "memoryHistory", out var mh) && mh.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in mh.EnumerateArray())
            {
                memHistory.Add(new MemorySampleDto(
                    GetString(item, "timestamp") ?? "",
                    GetLong(item, "managedBytes") ?? 0,
                    GetLong(item, "allocatedBytes") ?? 0));
            }
        }

        var pools = new List<ObjectPoolMetricDto>();
        if (TryGetPropertyIgnoreCase(root, "objectPoolStats", out var ps) && ps.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in ps.EnumerateArray())
            {
                pools.Add(new ObjectPoolMetricDto(
                    GetString(item, "poolName") ?? "Pool",
                    GetString(item, "objectType") ?? "",
                    (int)(GetLong(item, "poolSize") ?? 0),
                    (int)(GetLong(item, "activeCount") ?? 0),
                    (int)(GetLong(item, "availableCount") ?? 0),
                    GetLong(item, "totalAllocations") ?? 0,
                    GetLong(item, "totalReturns") ?? 0));
            }
        }

        var funcs = new List<FunctionMetricDto>();
        if (TryGetPropertyIgnoreCase(root, "functionMetrics", out var fm) && fm.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in fm.EnumerateArray())
            {
                funcs.Add(new FunctionMetricDto(
                    GetString(item, "functionName") ?? "<unknown>",
                    GetLong(item, "callCount") ?? 0,
                    GetDouble(item, "totalTimeMs") ?? 0,
                    GetDouble(item, "averageTimeMs") ?? 0,
                    GetDouble(item, "minTimeMs") ?? 0,
                    GetDouble(item, "maxTimeMs") ?? 0,
                    GetLong(item, "allocatedBytes") ?? 0));
            }
        }

        return new ProfileReportDto(
            GetString(root, "startTime"),
            GetString(root, "endTime"),
            GetDouble(root, "executionTimeMs"),
            GetLong(root, "memoryUsageBytes"),
            GetLong(root, "totalAllocatedBytes"),
            GetLong(root, "peakManagedHeapBytes"),
            GetLong(root, "gcCollectionCount"),
            GetLong(root, "functionCallCount"),
            GetLong(root, "variableLookupCount"),
            GetLong(root, "loopIterationCount"),
            GetLong(root, "objectAllocationCount"),
            GetDouble(root, "cacheHitRate"),
            memHistory,
            pools,
            funcs,
            sourceFilePath,
            sourceContentHash);
    }

    public static string FormatBytes(long? bytes)
    {
        if (bytes is null) return "未采集";
        if (bytes <= 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes.Value;
        int idx = 0;
        while (value >= 1024 && idx < units.Length - 1)
        {
            value /= 1024;
            idx++;
        }

        return value >= 100 || idx == 0 ? $"{value:0} {units[idx]}" : $"{value:0.00} {units[idx]}";
    }

    public static int? FindFunctionLine(string sourceText, string functionName)
    {
        var target = functionName.Trim();
        if (string.IsNullOrEmpty(target) || target is "<lambda>" or "<anonymous>")
        {
            return null;
        }

        var lines = sourceText.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var decl = FunctionDeclRegex().Match(lines[i]);
            if (decl.Success && decl.Groups[1].Value == target)
            {
                return i + 1;
            }

            var assign = FunctionAssignRegex().Match(lines[i]);
            if (assign.Success && assign.Groups[1].Value == target)
            {
                return i + 1;
            }
        }

        return null;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            if (obj.TryGetProperty(name, out value)) return true;
            foreach (var p in obj.EnumerateObject())
            {
                if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = p.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string? GetString(JsonElement obj, string name)
        => TryGetPropertyIgnoreCase(obj, name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static double? GetDouble(JsonElement obj, string name)
        => TryGetPropertyIgnoreCase(obj, name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var d) ? d : null;

    private static long? GetLong(JsonElement obj, string name)
        => TryGetPropertyIgnoreCase(obj, name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var l) ? l : null;
}
