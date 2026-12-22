using Old8Lang.Ide.Core.Runner;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>把打开文档诊断、项目检查问题与 CLI 运行诊断投影为问题面板列表。</summary>
public static class IdeProblemListBuilder
{
    public readonly record struct BuildResult(
        IReadOnlyList<ProblemItemViewModel> Problems,
        int Errors,
        int Warnings);

    public static BuildResult Build(
        IReadOnlyList<DocumentTabViewModel> openTabs,
        ProjectInspectionStore projectInspectionStore,
        RunDiagnostic? runDiagnostic,
        string sourceFilter,
        string severityFilter,
        string projectFilter,
        string? projectRoot)
    {
        var problemItems = new List<ProblemItemViewModel>();
        var errors = 0;
        var warnings = 0;

        string NormalizeSourceBucket(string? source, bool projectInspection = false)
        {
            if (projectInspection) return "项目检查";
            if (source is not null && source.Contains("CLI", StringComparison.OrdinalIgnoreCase)) return "CLI 运行";
            return "语言服务";
        }

        bool SourceMatches(string bucket) => sourceFilter == "全部" || sourceFilter == bucket;

        foreach (var tab in openTabs)
        {
            foreach (var d in tab.Diagnostics)
            {
                if (d.Severity == 1) errors++;
                else if (d.Severity == 2) warnings++;

                var sev = d.Severity switch
                {
                    1 => "错误",
                    2 => "警告",
                    3 => "信息",
                    _ => "提示"
                };

                if (severityFilter != "全部" && sev != severityFilter) continue;
                var source = string.IsNullOrWhiteSpace(d.Source) ? "Old8Lang LSP" : d.Source;
                if (!SourceMatches(NormalizeSourceBucket(source))) continue;
                if (!ProjectInspectionStore.MatchesProblemFilter(
                        sev, source, tab.FilePath, "全部", "全部", projectFilter, projectRoot ?? ""))
                {
                    continue;
                }

                problemItems.Add(new ProblemItemViewModel(
                    sev,
                    tab.FilePath,
                    tab.Title,
                    d.Range.Start.Line + 1,
                    d.Range.Start.Character + 1,
                    d.Message,
                    source));
            }
        }

        var openPaths = openTabs.Select(t => t.FilePath).ToList();
        foreach (var issue in projectInspectionStore.GetEffectiveIssues(openPaths))
        {
            var sev = issue.Severity switch
            {
                1 => "错误",
                2 => "警告",
                3 => "信息",
                _ => "提示"
            };
            if (issue.Severity == 1) errors++;
            else if (issue.Severity == 2) warnings++;
            if (severityFilter != "全部" && sev != severityFilter) continue;
            var source = string.IsNullOrWhiteSpace(issue.Source) ? "Old8Lang Project Inspection" : issue.Source;
            if (!SourceMatches("项目检查")) continue;
            if (!ProjectInspectionStore.MatchesProblemFilter(
                    sev, "项目检查", issue.FilePath, "全部", "全部", projectFilter, issue.RootDirectory))
            {
                continue;
            }

            problemItems.Add(new ProblemItemViewModel(
                sev,
                issue.FilePath,
                Path.GetFileName(issue.FilePath),
                issue.Line,
                issue.Column,
                issue.Message,
                issue.Code is { Length: > 0 } ? $"{source} [{issue.Code}]" : source));
        }

        if (runDiagnostic is not null)
        {
            errors++;
            if ((severityFilter is "全部" or "错误") && SourceMatches("CLI 运行") &&
                ProjectInspectionStore.MatchesProblemFilter(
                    "错误", "CLI 运行", runDiagnostic.FilePath, "全部", "全部", projectFilter, projectRoot ?? ""))
            {
                problemItems.Insert(0, new ProblemItemViewModel("错误", runDiagnostic.FilePath,
                    Path.GetFileName(runDiagnostic.FilePath), runDiagnostic.Line, runDiagnostic.Column,
                    runDiagnostic.Message, "Old8Lang CLI"));
            }
        }

        return new BuildResult(problemItems, errors, warnings);
    }
}
