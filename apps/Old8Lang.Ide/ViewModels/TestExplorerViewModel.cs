using System.Collections.ObjectModel;
using System.Globalization;
using Old8Lang.Ide.Core.Testing;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.Services;

namespace Old8Lang.Ide.ViewModels;

/// <summary>测试面板状态：发现的测试用例、运行记录、当前选中用例与状态摘要。</summary>
public sealed class TestExplorerViewModel : ViewModelBase
{
    public ObservableCollection<TestCaseRowViewModel> TestCases { get; } = [];
    public ObservableCollection<TestRunRecordViewModel> TestRuns { get; } = [];

    public TestCaseRowViewModel? SelectedTestCase
    {
        get => field;
        set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
            OnPropertyChanged();
        }
    }

    public string StatusText
    {
        get => field ?? "测试: 未发现入口";
        set
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            OnPropertyChanged();
        }
    }

    public void ReplaceCases(IEnumerable<TestCaseRowViewModel> cases)
    {
        TestCases.Clear();
        SelectedTestCase = null;
        foreach (var row in cases)
        {
            TestCases.Add(row);
        }
    }

    public void RecordRun(string runId, string status, int passed, int total, string detail)
    {
        TestRuns.Insert(0, new TestRunRecordViewModel(
            runId,
            DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            status,
            passed,
            total,
            detail));
    }

    /// <summary>需要重跑的用例；参数化声明已有失败的单组数据时只重跑这些数据</summary>
    public IReadOnlyList<string> FailedTestCaseIds()
    {
        var failed = TestCases.Where(t => string.Equals(t.Status, "failed", StringComparison.Ordinal) ||
                                          string.Equals(t.Status, "未完成", StringComparison.Ordinal) ||
                                          string.Equals(t.Status, "脚本失败", StringComparison.Ordinal)).ToList();
        var parentsWithFailedData = failed.Select(t => t.ParentCaseId).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. failed.Select(t => t.CaseId)
                .Where(id => !parentsWithFailedData.Contains(id))
                .Distinct(StringComparer.Ordinal)
        ];
    }

    public (string StatusText, string OutputLine) ProcessPendingDebug(
        string runId,
        TestCaseRowViewModel row,
        string eventsPath)
    {
        var events = TestRunEventReader.Read(eventsPath);
        TestRunEventReader.TryDelete(eventsPath);
        var summary = TestProtocol.Summarize(events);
        var caseEvent = TestProtocol.FindCaseResult(events, row.CaseId);
        if (caseEvent is not null)
        {
            row.Status = caseEvent.Status ?? "unknown";
            row.DurationMs = caseEvent.DurationMs;
            row.Error = TestProtocol.StripAnsi(caseEvent.Error);
        }
        else if (!summary.Complete)
        {
            row.Status = "未完成";
            row.Error = summary.Error;
        }
        else if (string.Equals(summary.Status, "no-match", StringComparison.Ordinal))
        {
            row.Status = "未匹配";
            row.Error = "调试筛选未匹配到该用例";
        }
        else if (string.Equals(summary.Status, "failed", StringComparison.Ordinal))
        {
            row.Status = "脚本失败";
            row.Error = TestProtocol.StripAnsi(summary.Error);
        }
        else
        {
            row.Status = "未完成";
            row.Error = "调试会话未返回该用例结果";
        }

        SyncDataRows(events, summary, [row.CaseId]);
        RecordRun(runId, $"调试:{summary.Status}", summary.Passed, summary.Total,
            $"DAP 单例调试：{row.Suite} > {row.Name}");
        return (
            $"测试调试: {summary.Status}（{summary.Passed}/{summary.Total} 通过）",
            $"[DAP 测试] {row.Suite} > {row.Name}：{row.Status}\n");
    }

    public TestRunSummary ApplyRunResults(
        IReadOnlyList<TestRunEventDto> events,
        IReadOnlyList<string>? filters,
        string runId,
        string? entryFilePath,
        int exitCode,
        out string statusText)
    {
        var summary = TestProtocol.Summarize(events);
        var caseEvents = events
            .Where(e => string.Equals(e.Kind, "case", StringComparison.Ordinal))
            .Where(e => !string.IsNullOrEmpty(e.CaseId))
            .GroupBy(e => e.CaseId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

        foreach (var row in TestCases)
        {
            // 只运行其中一组数据时，不能用它的结果代表整个声明。
            var inScope = filters is null || filters.Contains(row.CaseId, StringComparer.Ordinal);
            if ((caseEvents.ContainsKey(row.CaseId) || inScope) &&
                TestProtocol.FindCaseResult(events, row.CaseId) is { } ev)
            {
                row.Status = ev.Status ?? "unknown";
                row.DurationMs = ev.DurationMs;
                row.Error = TestProtocol.StripAnsi(ev.Error);
                continue;
            }

            if (filters is null || !filters.Contains(row.CaseId, StringComparer.Ordinal))
            {
                continue;
            }

            if (!summary.Complete)
            {
                row.Status = "未完成";
                row.Error = summary.Error;
            }
            else if (string.Equals(summary.Status, "no-match", StringComparison.Ordinal))
            {
                row.Status = "未匹配";
                row.Error = "筛选未匹配到该用例，未执行任何测试";
            }
            else if (string.Equals(summary.Status, "failed", StringComparison.Ordinal) && summary.Failed == 0)
            {
                row.Status = "脚本失败";
                row.Error = TestProtocol.StripAnsi(summary.Error);
            }
            else if (exitCode != 0 && summary.Passed == 0)
            {
                row.Status = "未完成";
                row.Error = $"测试进程以退出码 {exitCode} 结束，未获得用例结果";
            }
        }

        SyncDataRows(events, summary, filters);
        var knownCaseIds = TestCases.Select(t => t.CaseId).ToHashSet(StringComparer.Ordinal);
        foreach (var ev in caseEvents.Values)
        {
            if (knownCaseIds.Contains(ev.CaseId!) || ev.RuntimeDiscovered != true)
            {
                continue;
            }

            var row = new TestCaseRowViewModel
            {
                CaseId = ev.CaseId!,
                Suite = ev.Suite ?? "(未分组)",
                Name = ev.Case ?? "(未命名)",
                FilePath = entryFilePath ?? "",
                Line = 0,
                Column = 0,
                IsRuntimeDiscovered = true,
                Status = ev.Status ?? "unknown",
                DurationMs = ev.DurationMs,
                Error = TestProtocol.StripAnsi(ev.Error)
            };
            TestCases.Add(row);
            knownCaseIds.Add(row.CaseId);
        }

        RecordRun(
            runId,
            summary.Status,
            summary.Passed,
            summary.Total,
            filters is null ? "全部用例" : $"筛选 {filters.Count} 项");
        statusText = $"测试: {summary.Status}（{summary.Passed}/{summary.Total} 通过）";
        return summary;
    }

    /// <summary>
    /// 把参数化用例的各组数据挂到声明行下面；完整运行过的声明会移除已不存在的数据
    /// </summary>
    private void SyncDataRows(
        IReadOnlyList<TestRunEventDto> events,
        TestRunSummary summary,
        IReadOnlyList<string>? filters)
    {
        foreach (var parent in TestCases.Where(row => row.ParentCaseId is null).ToList())
        {
            var data = events
                .Where(e => string.Equals(e.Kind, "case", StringComparison.Ordinal) && !string.IsNullOrEmpty(e.CaseId) &&
                            string.Equals(e.ParentCaseId, parent.CaseId, StringComparison.Ordinal))
                .ToList();
            var existing = TestCases
                .Where(row => string.Equals(row.ParentCaseId, parent.CaseId, StringComparison.Ordinal))
                .ToDictionary(row => row.CaseId, StringComparer.Ordinal);
            var ranCompletely = summary.Complete && data.Count > 0 &&
                                (filters is null || filters.Contains(parent.CaseId, StringComparer.Ordinal));
            if (ranCompletely)
            {
                var current = data.Select(e => e.CaseId!).ToHashSet(StringComparer.Ordinal);
                foreach (var stale in existing.Values.Where(row => !current.Contains(row.CaseId)))
                {
                    TestCases.Remove(stale);
                }
            }

            var insertAt = TestCases.IndexOf(parent) + 1;
            foreach (var ev in data)
            {
                if (existing.TryGetValue(ev.CaseId!, out var row))
                {
                    row.Status = ev.Status ?? "unknown";
                    row.DurationMs = ev.DurationMs;
                    row.Error = TestProtocol.StripAnsi(ev.Error);
                    insertAt = TestCases.IndexOf(row) + 1;
                    continue;
                }

                TestCases.Insert(insertAt++, new TestCaseRowViewModel
                {
                    CaseId = ev.CaseId!,
                    ParentCaseId = parent.CaseId,
                    Suite = parent.Suite,
                    Name = ev.Case ?? "(未命名)",
                    FilePath = parent.FilePath,
                    Line = parent.Line,
                    Column = parent.Column,
                    IsRuntimeDiscovered = true,
                    Status = ev.Status ?? "unknown",
                    DurationMs = ev.DurationMs,
                    Error = TestProtocol.StripAnsi(ev.Error)
                });
            }
        }
    }
}
