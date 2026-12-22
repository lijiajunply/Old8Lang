using System.Text.Json;
using System.Text.RegularExpressions;

namespace Old8Lang.Ide.Core.Profiler;

public sealed record MemorySampleDto(
    string Timestamp,
    long ManagedBytes,
    long AllocatedBytes,
    double ElapsedMs = 0);

public sealed record FunctionMetricDto(
    string FunctionName,
    long CallCount,
    double TotalTimeMs,
    double AverageTimeMs,
    double MinTimeMs,
    double MaxTimeMs,
    long AllocatedBytes,
    double SelfTimeMs = 0,
    string? SourceFile = null,
    int Line = 0);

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

public sealed record PhaseBreakdownDto(
    double ParseMs,
    double CompileMs,
    double ExecuteMs)
{
    public double TotalMs => Math.Max(0.0001, ParseMs + CompileMs + ExecuteMs);
}

public sealed record CallTreeNodeDto(
    int Id,
    int ParentId,
    string FunctionName,
    string? SourceFile,
    int Line,
    long CallCount,
    double TotalTimeMs,
    double SelfTimeMs,
    long TotalAllocatedBytes,
    long SelfAllocatedBytes);

public sealed record GcEventDto(
    double ElapsedMs,
    int Generation,
    double DurationMs,
    long BeforeBytes,
    long AfterBytes);

public sealed record VmOpCodeMetricDto(
    string OpCode,
    long Count,
    double Ratio);

/// <summary>
/// 性能报告模型（兼容 Profile v1 与 v2）：
/// 使用可空数值明确区分“未采集”与真实零值，并支持调用树、阶段耗时、GC 时间轴与 VM OpCode 热点。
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
    string? SourceContentHash = null,
    int SchemaVersion = 1,
    string? Mode = null,
    PhaseBreakdownDto? PhaseBreakdown = null,
    IReadOnlyList<CallTreeNodeDto>? CallTree = null,
    IReadOnlyList<GcEventDto>? GcEvents = null,
    IReadOnlyList<VmOpCodeMetricDto>? VmTopOpCodes = null);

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

        var schemaVersion = (int)(GetLong(root, "schemaVersion") ?? 1);
        var mode = GetString(root, "mode");
        var entryFile = GetString(root, "entryFile") ?? sourceFilePath;

        var memHistory = new List<MemorySampleDto>();
        if (TryGetPropertyIgnoreCase(root, "memoryHistory", out var mh) && mh.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in mh.EnumerateArray())
            {
                memHistory.Add(new MemorySampleDto(
                    GetString(item, "timestamp") ?? "",
                    GetLong(item, "managedBytes") ?? 0,
                    GetLong(item, "allocatedBytes") ?? 0,
                    GetDouble(item, "elapsedMs") ?? 0));
            }
        }

        var gcEvents = new List<GcEventDto>();
        if (TryGetPropertyIgnoreCase(root, "timeline", out var timeline) && timeline.ValueKind == JsonValueKind.Object)
        {
            if (memHistory.Count == 0 && TryGetPropertyIgnoreCase(timeline, "samples", out var samples) && samples.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in samples.EnumerateArray())
                {
                    var elapsed = GetDouble(item, "elapsedMs") ?? 0;
                    memHistory.Add(new MemorySampleDto(
                        $"{elapsed:0.0}ms",
                        GetLong(item, "managedBytes") ?? 0,
                        GetLong(item, "allocatedBytes") ?? 0,
                        elapsed));
                }
            }

            if (TryGetPropertyIgnoreCase(timeline, "gcEvents", out var gcs) && gcs.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in gcs.EnumerateArray())
                {
                    gcEvents.Add(new GcEventDto(
                        GetDouble(item, "elapsedMs") ?? 0,
                        (int)(GetLong(item, "generation") ?? 0),
                        GetDouble(item, "durationMs") ?? 0,
                        GetLong(item, "beforeBytes") ?? 0,
                        GetLong(item, "afterBytes") ?? 0));
                }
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

        var vmOpCodes = new List<VmOpCodeMetricDto>();
        if (TryGetPropertyIgnoreCase(root, "backendMetrics", out var bm) && bm.ValueKind == JsonValueKind.Object)
        {
            if (TryGetPropertyIgnoreCase(bm, "vmTopOpCodes", out var ops) && ops.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in ops.EnumerateArray())
                {
                    vmOpCodes.Add(new VmOpCodeMetricDto(
                        GetString(item, "opCode") ?? "Unknown",
                        GetLong(item, "count") ?? 0,
                        GetDouble(item, "ratio") ?? 0));
                }
            }
        }

        PhaseBreakdownDto? phases = null;
        if (TryGetPropertyIgnoreCase(root, "phaseBreakdown", out var pb) && pb.ValueKind == JsonValueKind.Object)
        {
            phases = new PhaseBreakdownDto(
                GetDouble(pb, "parseMs") ?? 0,
                GetDouble(pb, "compileMs") ?? 0,
                GetDouble(pb, "executeMs") ?? 0);
        }

        var callTree = new List<CallTreeNodeDto>();
        if (TryGetPropertyIgnoreCase(root, "callTree", out var ct) && ct.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in ct.EnumerateArray())
            {
                callTree.Add(new CallTreeNodeDto(
                    (int)(GetLong(item, "id") ?? 0),
                    (int)(GetLong(item, "parentId") ?? 0),
                    GetString(item, "functionName") ?? "<unknown>",
                    GetString(item, "sourceFile"),
                    (int)(GetLong(item, "line") ?? 0),
                    GetLong(item, "callCount") ?? 0,
                    GetDouble(item, "totalTimeMs") ?? 0,
                    GetDouble(item, "selfTimeMs") ?? 0,
                    GetLong(item, "totalAllocatedBytes") ?? 0,
                    GetLong(item, "selfAllocatedBytes") ?? 0));
            }
        }

        var funcs = new List<FunctionMetricDto>();
        if (TryGetPropertyIgnoreCase(root, "functionMetrics", out var fm) && fm.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in fm.EnumerateArray())
            {
                var totalMs = GetDouble(item, "totalTimeMs") ?? 0;
                funcs.Add(new FunctionMetricDto(
                    GetString(item, "functionName") ?? "<unknown>",
                    GetLong(item, "callCount") ?? 0,
                    totalMs,
                    GetDouble(item, "averageTimeMs") ?? 0,
                    GetDouble(item, "minTimeMs") ?? 0,
                    GetDouble(item, "maxTimeMs") ?? 0,
                    GetLong(item, "allocatedBytes") ?? 0,
                    GetDouble(item, "selfTimeMs") ?? totalMs,
                    GetString(item, "sourceFile"),
                    (int)(GetLong(item, "line") ?? 0)));
            }
        }

        // 若 v2 只有 callTree 而无 functionMetrics，自动汇总 Hot Spots；若 v1 只有 functionMetrics，自动合成扁平 callTree
        if (funcs.Count == 0 && callTree.Count > 0)
        {
            foreach (var group in callTree.GroupBy(n => n.FunctionName, StringComparer.Ordinal))
            {
                var calls = group.Sum(n => n.CallCount);
                var totalMs = group.Sum(n => n.TotalTimeMs);
                var selfMs = group.Sum(n => n.SelfTimeMs);
                var alloc = group.Sum(n => n.TotalAllocatedBytes);
                var first = group.First();
                funcs.Add(new FunctionMetricDto(
                    group.Key,
                    calls,
                    totalMs,
                    calls > 0 ? totalMs / calls : 0,
                    0,
                    totalMs,
                    alloc,
                    selfMs,
                    first.SourceFile,
                    first.Line));
            }
        }
        else if (callTree.Count == 0 && funcs.Count > 0)
        {
            var id = 1;
            foreach (var f in funcs.OrderByDescending(x => x.TotalTimeMs))
            {
                callTree.Add(new CallTreeNodeDto(
                    id++,
                    0,
                    f.FunctionName,
                    f.SourceFile ?? entryFile,
                    f.Line,
                    f.CallCount,
                    f.TotalTimeMs,
                    f.SelfTimeMs > 0 ? f.SelfTimeMs : f.TotalTimeMs,
                    f.AllocatedBytes,
                    f.AllocatedBytes));
            }
        }

        var summaryObj = TryGetPropertyIgnoreCase(root, "summary", out var sumEl) && sumEl.ValueKind == JsonValueKind.Object
            ? sumEl
            : root;

        return new ProfileReportDto(
            GetString(root, "startTime"),
            GetString(root, "endTime"),
            GetDouble(root, "executionTimeMs") ?? GetDouble(summaryObj, "totalTimeMs"),
            GetLong(root, "memoryUsageBytes"),
            GetLong(root, "totalAllocatedBytes") ?? GetLong(summaryObj, "totalAllocatedBytes"),
            GetLong(root, "peakManagedHeapBytes") ?? GetLong(summaryObj, "peakManagedHeapBytes"),
            GetLong(root, "gcCollectionCount") ?? (gcEvents.Count > 0 ? gcEvents.Count : null),
            GetLong(root, "functionCallCount") ?? GetLong(summaryObj, "functionCallCount"),
            GetLong(root, "variableLookupCount"),
            GetLong(root, "loopIterationCount"),
            GetLong(root, "objectAllocationCount"),
            GetDouble(root, "cacheHitRate"),
            memHistory,
            pools,
            funcs,
            entryFile,
            sourceContentHash,
            schemaVersion,
            mode,
            phases,
            callTree,
            gcEvents,
            vmOpCodes);
    }

    public static string FormatBytes(long? bytes)
    {
        if (bytes is null) return "未采集";
        if (bytes <= 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes.Value;
        var idx = 0;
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
        for (var i = 0; i < lines.Length; i++)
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
