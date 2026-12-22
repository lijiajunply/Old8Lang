namespace Old8Lang.Ide.Core.Profiler;

/// <summary>单函数对比差异行（当前快照 vs 基线快照）。</summary>
public sealed record FunctionDiffRow(
    string FunctionName,
    double BaselineTimeMs,
    double CurrentTimeMs,
    double DeltaTimeMs,
    double DeltaPercent,
    long BaselineAllocatedBytes,
    long CurrentAllocatedBytes,
    long DeltaAllocatedBytes)
{
    public bool IsImprovement => DeltaTimeMs < -0.01;
    public bool IsRegression => DeltaTimeMs > 0.01;
}

/// <summary>已保存的性能报告快照元数据。</summary>
public sealed record ProfilerSnapshotEntry(
    string Id,
    string Label,
    string Mode,
    DateTimeOffset CapturedAt,
    ProfileReportDto Report);

/// <summary>三模式横向对比行（Interpreter vs VM vs IL）。</summary>
public sealed record CrossModeComparisonRow(
    string Mode,
    double TotalTimeMs,
    double ParseMs,
    double CompileMs,
    double ExecuteMs,
    long PeakHeapBytes,
    double SpeedupVsInterpreter);

/// <summary>
/// 性能快照历史管理（最多 10 份）与差异对比计算器。
/// </summary>
public sealed class ProfilerSnapshotHistory(int maxSnapshots = 10)
{
    private readonly List<ProfilerSnapshotEntry> _entries = [];

    public IReadOnlyList<ProfilerSnapshotEntry> Entries => _entries;
    public ProfilerSnapshotEntry? Baseline { get; private set; }

    public ProfilerSnapshotEntry Record(string label, string mode, ProfileReportDto report)
    {
        var entry = new ProfilerSnapshotEntry(
            Guid.NewGuid().ToString("N")[..8],
            label,
            mode,
            DateTimeOffset.Now,
            report);
        _entries.Insert(0, entry);
        if (_entries.Count > maxSnapshots)
        {
            _entries.RemoveAt(_entries.Count - 1);
        }

        Baseline ??= entry;
        return entry;
    }

    public void SetBaseline(ProfilerSnapshotEntry entry) => Baseline = entry;

    public static IReadOnlyList<FunctionDiffRow> ComputeDiff(ProfileReportDto baseline, ProfileReportDto current)
    {
        var baseMap = baseline.FunctionMetrics.ToDictionary(f => f.FunctionName, StringComparer.Ordinal);
        var curMap = current.FunctionMetrics.ToDictionary(f => f.FunctionName, StringComparer.Ordinal);
        var allNames = baseMap.Keys.Union(curMap.Keys, StringComparer.Ordinal);

        List<FunctionDiffRow> rows = [];
        foreach (var name in allNames)
        {
            baseMap.TryGetValue(name, out var b);
            curMap.TryGetValue(name, out var c);
            var bMs = b?.TotalTimeMs ?? 0;
            var cMs = c?.TotalTimeMs ?? 0;
            var deltaMs = cMs - bMs;
            var deltaPct = bMs > 0.0001 ? deltaMs / bMs * 100.0 : (cMs > 0 ? 100.0 : 0.0);
            var bAlloc = b?.AllocatedBytes ?? 0;
            var cAlloc = c?.AllocatedBytes ?? 0;

            rows.Add(new FunctionDiffRow(
                name,
                bMs,
                cMs,
                deltaMs,
                deltaPct,
                bAlloc,
                cAlloc,
                cAlloc - bAlloc));
        }

        return [.. rows.OrderByDescending(r => Math.Abs(r.DeltaTimeMs))];
    }

    public static IReadOnlyList<CrossModeComparisonRow> BuildCrossModeComparison(
        IReadOnlyDictionary<string, ProfileReportDto> reportsByMode)
    {
        var interpMs = reportsByMode.TryGetValue("Interpreter", out var interp)
            ? Math.Max(0.0001, interp.ExecutionTimeMs ?? interp.PhaseBreakdown?.TotalMs ?? 0.0001)
            : 0.0;

        List<CrossModeComparisonRow> rows = [];
        foreach (var (mode, report) in reportsByMode)
        {
            var total = report.ExecutionTimeMs ?? report.PhaseBreakdown?.TotalMs ?? 0.0;
            var parse = report.PhaseBreakdown?.ParseMs ?? 0.0;
            var compile = report.PhaseBreakdown?.CompileMs ?? 0.0;
            var exec = report.PhaseBreakdown?.ExecuteMs ?? total;
            var speedup = interpMs > 0.0001 && total > 0.0001 ? interpMs / total : 1.0;

            rows.Add(new CrossModeComparisonRow(
                mode,
                total,
                parse,
                compile,
                exec,
                report.PeakManagedHeapBytes ?? 0,
                speedup));
        }

        return rows;
    }
}
