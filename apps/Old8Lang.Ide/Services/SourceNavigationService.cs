using System.Collections.ObjectModel;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>源码位置导航所需的宿主状态与回调。</summary>
public interface ISourceNavigationHost
{
    DocumentTabViewModel? ActiveTab { get; }
    ObservableCollection<ProblemItemViewModel> Problems { get; }
    ProfilerViewModel Profiler { get; }
    string StatusBarMessage { get; set; }
    Task OpenFileAsync(string filePath);
    void NavigateToLocation(string filePath, int line, int column);
}

/// <summary>
/// 源码位置导航编排：跳转源码位置并记录导航历史、按诊断顺序定位上/下一条问题（回绕与边界提示）、
/// 以及按性能分析函数项定位到对应源码行。
/// </summary>
public sealed class SourceNavigationService(
    NavigationHistoryService navigationHistoryService,
    ISourceNavigationHost host)
{
    private int _diagnosticNavIndex = -1;

    public async Task JumpToSourceAsync(string? filePath, int line, int column = 1)
    {
        if (line <= 0) return;
        if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
        {
            await host.OpenFileAsync(filePath);
            if (!navigationHistoryService.IsRecordingSuppressed)
            {
                navigationHistoryService.RecordNavigationVisit(filePath, line, Math.Max(1, column));
            }
            host.NavigateToLocation(filePath, line, Math.Max(1, column));
        }
        else if (host.ActiveTab is not null)
        {
            if (!navigationHistoryService.IsRecordingSuppressed)
            {
                navigationHistoryService.RecordNavigationVisit(host.ActiveTab.FilePath, line, Math.Max(1, column));
            }
            host.NavigateToLocation(host.ActiveTab.FilePath, line, Math.Max(1, column));
        }
    }

    public async Task NavigateProblemAsync(bool next)
    {
        var locatable = host.Problems
            .Where(p => !string.IsNullOrWhiteSpace(p.FilePath) && p.Line > 0)
            .Select(p => new DiagnosticLocation(p.FilePath, p.Line, p.Column, p.FileName, p.Message, p.Severity))
            .ToArray();
        var currentIndex = locatable.Length == 0
            ? -1
            : Math.Clamp(_diagnosticNavIndex, -1, locatable.Length - 1);
        var result = next
            ? DiagnosticNavigation.Next(locatable, currentIndex)
            : DiagnosticNavigation.Previous(locatable, currentIndex);
        _diagnosticNavIndex = result.Index;
        if (result.Target is { } target)
        {
            await JumpToSourceAsync(target.FilePath, target.Line, Math.Max(1, target.Column));
        }

        host.StatusBarMessage = result.Message;
    }

    public async Task JumpToProfiledFunctionAsync(FunctionBarItem item)
    {
        var report = host.Profiler.CurrentReport;
        if (report?.SourceFilePath is null || !File.Exists(report.SourceFilePath)) return;
        await host.OpenFileAsync(report.SourceFilePath);
        if (host.ActiveTab is null) return;

        var line = ProfilerReportParser.FindFunctionLine(host.ActiveTab.Document.Text, item.FunctionName);
        if (line is null)
        {
            host.StatusBarMessage = $"无法定位函数 {item.FunctionName}（可能是匿名函数或源码已变更）";
            return;
        }

        host.NavigateToLocation(host.ActiveTab.FilePath, line.Value, 1);
    }
}
