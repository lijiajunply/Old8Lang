using System.Collections.ObjectModel;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using Old8Lang.Ide.Core.Profiler;

namespace Old8Lang.Ide.ViewModels;

public sealed record FunctionBarItem(
    string FunctionName,
    long CallCount,
    double TotalTimeMs,
    double AverageTimeMs,
    string AllocatedDisplay,
    double BarWidth);

/// <summary>
/// 原生 Avalonia 性能与内存分析面板 ViewModel（F01/F02）。
/// 严格区分“未采集”与真实零值，并校验报告源码哈希与当前编辑内容一致性。
/// </summary>
public partial class ProfilerViewModel : ViewModelBase
{
    private ProfileReportDto? _currentReport;

    [ObservableProperty]
    public partial string StatusText { get; set; } = "点击“性能分析”以当前模式运行并生成报告。";

    [ObservableProperty]
    public partial bool IsSourceMismatch { get; set; }

    [ObservableProperty]
    public partial string ExecutionTimeDisplay { get; set; } = "未采集";

    [ObservableProperty]
    public partial string PeakHeapDisplay { get; set; } = "未采集";

    [ObservableProperty]
    public partial string TotalAllocatedDisplay { get; set; } = "未采集";

    [ObservableProperty]
    public partial string GcCountDisplay { get; set; } = "未采集";

    [ObservableProperty]
    public partial string FunctionCallsDisplay { get; set; } = "未采集";

    [ObservableProperty]
    public partial string CacheHitRateDisplay { get; set; } = "未采集";

    [ObservableProperty]
    public partial string HeapChartHint { get; set; } = "无内存采样数据（当前模式未采集内存历史）";

    [ObservableProperty]
    public partial bool IsEditorHeatmapEnabled { get; set; }

    public ProfilerSnapshotHistory SnapshotHistory { get; } = new();
    public ObservableCollection<Point> HeapChartPoints { get; } = [];
    public ObservableCollection<FunctionBarItem> TopFunctions { get; } = [];
    public ObservableCollection<FunctionMetricDto> HotSpots { get; } = [];
    public ObservableCollection<VmOpCodeMetricDto> VmOpCodes { get; } = [];
    public ObservableCollection<FunctionDiffRow> DiffRows { get; } = [];
    public ObservableCollection<ObjectPoolMetricDto> ObjectPools { get; } = [];

    public ProfileReportDto? CurrentReport => _currentReport;

    public void PinCurrentAsBaseline()
    {
        if (SnapshotHistory.Entries.Count > 0)
        {
            SnapshotHistory.SetBaseline(SnapshotHistory.Entries[0]);
            RefreshDiff();
        }
    }

    public void RefreshDiff()
    {
        DiffRows.Clear();
        if (_currentReport is null || SnapshotHistory.Baseline is null) return;
        foreach (var row in ProfilerSnapshotHistory.ComputeDiff(SnapshotHistory.Baseline.Report, _currentReport))
        {
            DiffRows.Add(row);
        }
    }

    public void ApplyReport(ProfileReportDto report, string modeLabel)
    {
        _currentReport = report;
        IsSourceMismatch = false;
        StatusText = $"性能报告已生成（模式：{modeLabel}）";

        ExecutionTimeDisplay = report.ExecutionTimeMs.HasValue ? $"{report.ExecutionTimeMs.Value:0.00} ms" : "未采集";
        PeakHeapDisplay = ProfilerReportParser.FormatBytes(report.PeakManagedHeapBytes);
        TotalAllocatedDisplay = ProfilerReportParser.FormatBytes(report.TotalAllocatedBytes);
        GcCountDisplay = report.GcCollectionCount.HasValue ? report.GcCollectionCount.Value.ToString() : "未采集";
        FunctionCallsDisplay = report.FunctionCallCount.HasValue ? report.FunctionCallCount.Value.ToString() : "未采集";
        CacheHitRateDisplay = report.CacheHitRate.HasValue ? $"{report.CacheHitRate.Value * 100:0.0}%" : "未采集";

        // 构造堆趋势折线点（归一化到 420x100 画布）
        HeapChartPoints.Clear();
        if (report.MemoryHistory.Count >= 2)
        {
            var maxBytes = Math.Max(1L, report.MemoryHistory.Max(s => s.ManagedBytes));
            const double width = 420.0;
            const double height = 96.0;
            for (int i = 0; i < report.MemoryHistory.Count; i++)
            {
                var x = (double)i / (report.MemoryHistory.Count - 1) * width;
                var y = height - ((double)report.MemoryHistory[i].ManagedBytes / maxBytes * (height - 8)) - 4;
                HeapChartPoints.Add(new Point(x, y));
            }

            HeapChartHint = $"采样点 {report.MemoryHistory.Count} · 峰值 {ProfilerReportParser.FormatBytes(maxBytes)}";
        }
        else
        {
            HeapChartHint = "未采集足够内存采样点（不伪造趋势曲线）";
        }

        // Top 10 函数耗时
        TopFunctions.Clear();
        var top = report.FunctionMetrics
            .OrderByDescending(f => f.TotalTimeMs)
            .Take(10)
            .ToList();
        var maxMs = Math.Max(0.001, top.FirstOrDefault()?.TotalTimeMs ?? 1.0);
        foreach (var f in top)
        {
            TopFunctions.Add(new FunctionBarItem(
                f.FunctionName,
                f.CallCount,
                f.TotalTimeMs,
                f.AverageTimeMs,
                ProfilerReportParser.FormatBytes(f.AllocatedBytes),
                Math.Max(6, f.TotalTimeMs / maxMs * 180)));
        }

        // 对象池统计
        ObjectPools.Clear();
        foreach (var p in report.ObjectPoolStats)
        {
            ObjectPools.Add(p);
        }

        // Profile v2 Hot Spots（按 SelfTimeMs 降序）、VM OpCode 热点与快照历史对比
        HotSpots.Clear();
        foreach (var f in report.FunctionMetrics.OrderByDescending(x => x.SelfTimeMs))
        {
            HotSpots.Add(f);
        }

        VmOpCodes.Clear();
        foreach (var op in (report.VmTopOpCodes ?? []).OrderByDescending(x => x.Count).Take(20))
        {
            VmOpCodes.Add(op);
        }

        SnapshotHistory.Record($"{modeLabel} @ {DateTime.Now:HH:mm:ss}", modeLabel, report);
        RefreshDiff();
    }

    public void CheckSourceHash(string? currentHash)
    {
        if (_currentReport?.SourceContentHash is null || currentHash is null)
        {
            IsSourceMismatch = false;
            return;
        }

        IsSourceMismatch = !string.Equals(_currentReport.SourceContentHash, currentHash, StringComparison.Ordinal);
    }
}
