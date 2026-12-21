using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Ide.Core.Runner;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Worker;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Services;
using Old8Lang.Ide.Core.Sessions;
using Old8Lang.Ide.Core.Testing;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    private void UpdateStaleState()
    {
        var (entryPath, _) = ResolveCurrentEntry();
        if (entryPath is null) return;
        var fp = _workspaceService.ComputeBuildFingerprint(
            entryPath,
            SelectedMode,
            ParsePreprocessorSymbols(),
            SelectedEnvironment == DefaultEnvironmentLabel ? null : SelectedEnvironment);
        Artifact.CheckStale(fp);
    }

    private void RebuildProblemsList()
    {
        Problems.Clear();
        int errors = 0;
        int warnings = 0;
        var sourceFilter = ProblemSourceFilter;
        string NormalizeSourceBucket(string? source, bool projectInspection = false)
        {
            if (projectInspection) return "项目检查";
            if (source is not null && source.Contains("CLI", StringComparison.OrdinalIgnoreCase)) return "CLI 运行";
            return "语言服务";
        }

        bool SourceMatches(string bucket) => sourceFilter == "全部" || sourceFilter == bucket;

        foreach (var tab in OpenTabs)
        {
            var projectRoot = _activeProjectContext.RootDirectory;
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

                if (ProblemSeverityFilter != "全部" && sev != ProblemSeverityFilter) continue;
                var source = string.IsNullOrWhiteSpace(d.Source) ? "Old8Lang LSP" : d.Source;
                if (!SourceMatches(NormalizeSourceBucket(source))) continue;
                if (!ProjectInspectionStore.MatchesProblemFilter(
                        sev, source, tab.FilePath, "全部", "全部", ProblemProjectFilter, projectRoot))
                {
                    continue;
                }

                Problems.Add(new ProblemItemViewModel(
                    sev,
                    tab.FilePath,
                    tab.Title,
                    d.Range.Start.Line + 1,
                    d.Range.Start.Character + 1,
                    d.Message,
                    source));
            }
        }

        var openPaths = OpenTabs.Select(t => t.FilePath).ToList();
        foreach (var issue in _projectInspectionStore.GetEffectiveIssues(openPaths))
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
            if (ProblemSeverityFilter != "全部" && sev != ProblemSeverityFilter) continue;
            var source = string.IsNullOrWhiteSpace(issue.Source) ? "Old8Lang Project Inspection" : issue.Source;
            if (!SourceMatches("项目检查")) continue;
            if (!ProjectInspectionStore.MatchesProblemFilter(
                    sev, "项目检查", issue.FilePath, "全部", "全部", ProblemProjectFilter, issue.RootDirectory))
            {
                continue;
            }

            Problems.Add(new ProblemItemViewModel(
                sev,
                issue.FilePath,
                Path.GetFileName(issue.FilePath),
                issue.Line,
                issue.Column,
                issue.Message,
                issue.Code is { Length: > 0 } ? $"{source} [{issue.Code}]" : source));
        }

        if (_runDiagnostic is { } error)
        {
            errors++;
            if ((ProblemSeverityFilter is "全部" or "错误") && SourceMatches("CLI 运行") &&
                ProjectInspectionStore.MatchesProblemFilter(
                    "错误", "CLI 运行", error.FilePath, "全部", "全部", ProblemProjectFilter, _activeProjectContext.RootDirectory))
            {
                Problems.Insert(0, new ProblemItemViewModel("错误", error.FilePath, Path.GetFileName(error.FilePath),
                    error.Line, error.Column, error.Message, "Old8Lang CLI"));
            }
        }

        ErrorCount = errors;
        WarningCount = warnings;
    }

    partial void OnProblemSeverityFilterChanged(string value) => RebuildProblemsList();

    private void ClearRunDiagnostic()
    {
        if (_runDiagnostic is null) return;
        _runDiagnostic = null;
        RebuildProblemsList();
    }

    private void ClearOutput()
    {
        ClearRunDiagnostic();
        _outputBuffer.Clear();
        OutputText = "";
    }

    private void AppendSessionOutput(long sessionId, string text, bool allowAfterStop = false)
    {
        if (allowAfterStop)
        {
            if (!_runSession.IsCurrentSession(sessionId)) return;
        }
        else if (!_runSession.TryAcceptOutput(sessionId))
        {
            return;
        }

        AppendOutput(text);
    }

    private void AppendOutput(string text)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _outputBuffer.Append(text);
            if (_outputBuffer.Length > 200_000)
            {
                _outputBuffer.Remove(0, _outputBuffer.Length - 150_000);
            }

            OutputText = _outputBuffer.ToString();
        });
    }

    private void AppendBuildLog(string line)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _buildLogBuffer.AppendLine($"[{DateTime.Now:HH:mm:ss}] {line}");
            if (_buildLogBuffer.Length > 100_000)
            {
                _buildLogBuffer.Remove(0, _buildLogBuffer.Length - 80_000);
            }

            BuildLogText = _buildLogBuffer.ToString();
        });
    }

    private static string ComputeTextHash(string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash)[..16];
    }

    public async ValueTask DisposeAsync()
    {
        SaveSession();
        UnifiedSearch.Dispose();
        _astDebounceCts?.Cancel();
        _localDocDebounceCts?.Cancel();
        _runCts?.Cancel();
        _buildCts?.Cancel();
        _interpreterSession?.Dispose();
        _interpreterSession = null;
        _runnerService.Dispose();
        _workspaceService.Dispose();
        await _dapClient.DisposeAsync();
        await _workerClient.DisposeAsync();
        await _lspClient.DisposeAsync();
    }
} 
