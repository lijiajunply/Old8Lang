using System.Collections.ObjectModel;
using Old8Lang.Ide.Models;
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
    private void RefreshWorkspaceFromSavedConfig()
    {
        var root = _workspaceService.Current.RootDirectory;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return;

        var state = _workspaceService.OpenFolderOrProject(root);
        var documentPath = ActiveTab?.FilePath;
        var resolved = _workspaceService.ResolveDocumentContext(documentPath);

        ApplyActiveProjectContext(resolved, documentPath, restoreSelection: false);
        LoadProjectScripts(_activeProjectContext);
        UpdateStaleState();
        OnPropertyChanged(nameof(ActiveContextSummary));
        OnPropertyChanged(nameof(ToolResolutionSummary));
        OnPropertyChanged(nameof(ServiceHealthTooltip));
        EditorDecorationsChanged?.Invoke();
    }

    private (ProjectScriptEntry Entry, string FilePath, string ScriptName)? ResolveTestEntry()
    {
        if (_activeProjectContext.Kind != WorkspaceKind.Project ||
            string.IsNullOrWhiteSpace(_activeProjectContext.RootDirectory) ||
            _activeProjectContext.ConfigError is not null)
        {
            return null;
        }

        var entry = ProjectScripts.FirstOrDefault(e =>
            !e.IsEnvironmentScript && string.Equals(e.Name, "test", StringComparison.Ordinal));
        if (entry is null)
        {
            return null;
        }

        var target = TestProtocol.ExtractScriptTarget(entry.Command);
        if (string.IsNullOrWhiteSpace(target))
        {
            return null;
        }

        var filePath = Path.GetFullPath(Path.Combine(_activeProjectContext.RootDirectory, target));
        if (!File.Exists(filePath))
        {
            return null;
        }

        return (entry, filePath, entry.Name);
    }

    [RelayCommand]
    public async Task RefreshTestsAsync()
    {
        var resolved = ResolveTestEntry();
        if (resolved is null)
        {
            TestCases.Clear();
            SelectedTestCase = null;
            TestStatusText = _activeProjectContext.Kind == WorkspaceKind.Project
                ? "测试: 未配置指向现存 .old8 文件的 test 脚本"
                : "测试: 需要包含 o8package.json 的项目";
            return;
        }

        _testEntryFilePath = resolved.Value.FilePath;
        if (!_lspClient.IsRunning)
        {
            await EnsureLspStartedAsync(_activeProjectContext.RootDirectory);
        }

        if (!_lspClient.IsRunning)
        {
            TestStatusText = "测试: LSP 未连接，无法静态发现";
            return;
        }

        try
        {
            var discovery = await _lspClient.DiscoverTestsAsync(_testEntryFilePath);
            if (discovery is null)
            {
                TestStatusText = "测试: 未能获取静态发现结果";
                return;
            }

            TestCases.Clear();
            SelectedTestCase = null;
            foreach (var item in discovery.Cases)
            {
                TestCases.Add(new TestCaseRowViewModel
                {
                    CaseId = item.Id,
                    Suite = item.Suite,
                    Name = item.Name,
                    FilePath = _testEntryFilePath,
                    Line = item.Line + 1,
                    Column = item.Column,
                    Status = "未运行"
                });
            }

            TestStatusText = TestCases.Count == 0
                ? "测试: 未发现 TestRunner.Describe/It 字面量用例（动态注册在运行时发现）"
                : $"测试: 发现 {TestCases.Count} 个用例";
        }
        catch (Exception ex)
        {
            TestStatusText = $"测试发现失败：{ex.Message}";
        }
    }

    [RelayCommand]
    public async Task RunAllTestsAsync()
    {
        if (TestCases.Count == 0)
        {
            await RefreshTestsAsync();
        }

        await RunTestsAsync(filters: null);
    }

    [RelayCommand]
    public async Task RunSelectedTestAsync()
    {
        if (SelectedTestCase is null)
        {
            StatusBarMessage = "请先在测试列表中选中一个用例。";
            return;
        }

        await RunTestsAsync([SelectedTestCase.CaseId]);
    }

    [RelayCommand]
    public async Task DebugSelectedTestAsync()
    {
        if (SelectedTestCase is null)
        {
            StatusBarMessage = "请先在测试列表中选中一个用例，再启动 DAP 测试调试。";
            return;
        }

        var resolved = ResolveTestEntry();
        if (resolved is null)
        {
            StatusBarMessage = "未配置可调试的 test 脚本入口。";
            return;
        }

        var testFile = resolved.Value.FilePath;
        var row = SelectedTestCase;
        if (row.Line <= 0)
        {
            StatusBarMessage = "动态发现的用例无法在静态测试树中启动单例调试，请先静态定义该用例。";
            return;
        }

        var sessionId = _debugSession.TryBeginStart($"DAP 测试：{row.Name}");
        if (sessionId is null)
        {
            return;
        }

        var sid = sessionId.Value;
        await ResetDebugSessionTokenAsync($"dap-{sid}");
        DebugSession.ActiveSessionId = sid;
        try
        {
            if (!await SaveDirtyDocumentsBeforeActionAsync(testFile))
            {
                _debugSession.CompleteFailed(sid, StatusBarMessage);
                return;
            }

            var root = _activeProjectContext.RootDirectory;
            if (string.IsNullOrWhiteSpace(root))
            {
                root = Path.GetDirectoryName(testFile) ?? Directory.GetCurrentDirectory();
            }

            Debug.ClearRuntimeState();
            IsBottomDebugAreaVisible = true;
            BottomTabIndex = 4;

            var debugEnv = _workspaceService.ResolveEnvironmentVariables(BuildCurrentRunConfig(testFile), _activeProjectContext);
            var caps = await _dapClient.ConnectStdioAsync(root, debugEnv);
            if (!_debugSession.IsCurrentSession(sid)) return;
            Debug.ApplyCapabilities(caps);
            await SyncAllBreakpointsToDapAsync();

            var runId = $"test-debug-{DateTime.Now:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
            var eventsPath = Path.Combine(Path.GetTempPath(), $"old8lang-{runId}.jsonl");
            _pendingTestDebug = new PendingTestDebug(eventsPath, runId, row);
            await _dapClient.LaunchAsync(
                testFile,
                mode: "interpreter",
                stopOnEntry: Debug.StopOnEntry,
                noDebug: false,
                cwd: root,
                preprocessorSymbols: ParsePreprocessorSymbols(),
                testFilter: [row.CaseId],
                testEvents: eventsPath,
                testRunId: runId);
            if (caps.SupportsConfigurationDoneRequest)
            {
                await _dapClient.ConfigurationDoneAsync();
            }

            _debugSession.TryMarkRunning(sid);
            StatusBarMessage = $"正在调试测试 ({row.Suite} > {row.Name})";
        }
        catch (Exception ex)
        {
            _pendingTestDebug = null;
            _debugSession.CompleteFailed(sid, ex.Message);
            AppendOutput($"[DAP 测试] {ex.Message}\n");
        }
    }

    private void ProcessPendingTestDebug()
    {
        var pending = _pendingTestDebug;
        _pendingTestDebug = null;
        if (pending is null)
        {
            return;
        }

        var events = ReadTestEvents(pending.EventsPath);
        TryDeleteTempFile(pending.EventsPath);
        var summary = TestProtocol.Summarize(events);
        var caseEvent = events.FirstOrDefault(e =>
            string.Equals(e.Kind, "case", StringComparison.Ordinal) &&
            string.Equals(e.CaseId, pending.Row.CaseId, StringComparison.Ordinal));
        if (caseEvent is not null)
        {
            pending.Row.Status = caseEvent.Status ?? "unknown";
            pending.Row.DurationMs = caseEvent.DurationMs;
            pending.Row.Error = TestProtocol.StripAnsi(caseEvent.Error);
        }
        else if (!summary.Complete)
        {
            pending.Row.Status = "未完成";
            pending.Row.Error = summary.Error;
        }
        else if (string.Equals(summary.Status, "no-match", StringComparison.Ordinal))
        {
            pending.Row.Status = "未匹配";
            pending.Row.Error = "调试筛选未匹配到该用例";
        }
        else if (string.Equals(summary.Status, "failed", StringComparison.Ordinal))
        {
            pending.Row.Status = "脚本失败";
            pending.Row.Error = TestProtocol.StripAnsi(summary.Error);
        }
        else
        {
            pending.Row.Status = "未完成";
            pending.Row.Error = "调试会话未返回该用例结果";
        }

        TestRuns.Insert(0, new TestRunRecordViewModel(
            pending.RunId,
            DateTime.Now.ToString("HH:mm:ss"),
            $"调试:{summary.Status}",
            summary.Passed,
            summary.Total,
            $"DAP 单例调试：{pending.Row.Suite} > {pending.Row.Name}"));
        TestStatusText = $"测试调试: {summary.Status}（{summary.Passed}/{summary.Total} 通过）";
        AppendOutput($"[DAP 测试] {pending.Row.Suite} > {pending.Row.Name}：{pending.Row.Status}\n");
    }

    [RelayCommand]
    public async Task RerunFailedTestsAsync()
    {
        var failed = TestCases.Where(t => string.Equals(t.Status, "failed", StringComparison.Ordinal) ||
                                           string.Equals(t.Status, "未完成", StringComparison.Ordinal) ||
                                           string.Equals(t.Status, "脚本失败", StringComparison.Ordinal))
            .Select(t => t.CaseId)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (failed.Count == 0)
        {
            StatusBarMessage = "没有失败或未完成的测试用例可重跑。";
            return;
        }

        await RunTestsAsync(failed);
    }

    private async Task RunTestsAsync(IReadOnlyList<string>? filters)
    {
        var resolved = ResolveTestEntry();
        if (resolved is null)
        {
            TestStatusText = "测试: 未配置指向现存 .old8 文件的 test 脚本；可在 o8package.json 的 scripts 添加 \"test\": \"run tests/test_main.old8\"";
            StatusBarMessage = TestStatusText;
            return;
        }

        var entry = resolved.Value.Entry;
        var testFilePath = resolved.Value.FilePath;
        _testEntryFilePath = testFilePath;

        var configTab = OpenTabs.FirstOrDefault(t =>
            t.IsProjectConfig &&
            !string.IsNullOrWhiteSpace(_activeProjectContext.ConfigFilePath) &&
            string.Equals(t.FilePath, _activeProjectContext.ConfigFilePath, StringComparison.OrdinalIgnoreCase));
        if (configTab is { IsDirty: true })
        {
            if (configTab.CheckExternalModification())
            {
                StatusBarMessage = "项目配置已被外部修改，已中止测试运行；请先重载或覆盖保存。";
                return;
            }

            if (ConfirmSaveAndRunAsync is not null && !await ConfirmSaveAndRunAsync("测试"))
            {
                return;
            }

            try
            {
                await SaveTabAsync(configTab);
            }
            catch (Exception ex)
            {
                StatusBarMessage = $"保存配置失败：{ex.Message}，已中止测试运行。";
                return;
            }
        }

        var testTab = OpenTabs.FirstOrDefault(t =>
            string.Equals(t.FilePath, testFilePath, StringComparison.OrdinalIgnoreCase));
        if (testTab is { IsDirty: true })
        {
            if (ConfirmSaveAndRunAsync is not null && !await ConfirmSaveAndRunAsync(testTab.Title))
            {
                return;
            }

            try
            {
                await SaveTabAsync(testTab);
            }
            catch (Exception ex)
            {
                StatusBarMessage = $"保存测试入口失败：{ex.Message}，已中止测试运行。";
                return;
            }
        }

        var sessionLabel = filters is null ? "测试（全部）" : $"测试（{filters.Count} 个用例）";
        var sessionId = _runSession.TryBeginStart(sessionLabel);
        if (sessionId is null)
        {
            return;
        }

        var sid = sessionId.Value;
        var runId = $"test-{DateTime.Now:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
        var eventsPath = Path.Combine(Path.GetTempPath(), $"old8lang-{runId}.jsonl");
        var extraArgs = TestProtocol.BuildRunArguments(filters ?? [], eventsPath, runId);

        try
        {
            _runCts?.Cancel();
            _runCts = new CancellationTokenSource();
            var ct = _runCts.Token;

            ClearOutput();
            IsBottomDebugAreaVisible = true;
            BottomTabIndex = 4;
            IsProjectScriptRunning = true;
            ActiveProjectScript = entry;
            TestStatusText = filters is null
                ? "测试: 运行全部用例..."
                : $"测试: 运行筛选的 {filters.Count} 个用例...";
            StatusBarMessage = TestStatusText;

            if (!_runSession.TryMarkRunning(sid))
            {
                _runSession.CompleteExited(sid, null);
                return;
            }

            var commandUsesEnvFile = ProjectScriptIndex.CommandDeclaresEnvFile(entry.Command);
            var envVars = commandUsesEnvFile
                ? null
                : _workspaceService.ResolveEnvironmentVariables(BuildCurrentRunConfig(null), _activeProjectContext);
            AppendSessionOutput(sid, $">>> {(commandUsesEnvFile ? "(脚本显式 --env，跳过 IDE 环境注入) " : "")}run {entry.Name}");
            var projectRoot = _activeProjectContext.RootDirectory ?? string.Empty;

            var exitCode = await _runnerService.RunScriptAsync(
                entry.Name,
                projectRoot,
                extraArgs: extraArgs,
                environmentVariables: envVars,
                onOutput: line => AppendSessionOutput(sid, line + "\n"),
                onError: line => AppendSessionOutput(sid, "[stderr] " + line + "\n"),
                cancellationToken: ct);

            var events = ReadTestEvents(eventsPath);
            TryDeleteTempFile(eventsPath);
            ApplyTestRunResults(sid, events, filters, runId, exitCode);

            if (_runSession.CompleteExited(sid, exitCode))
            {
                AppendSessionOutput(sid, $"\n>>> 测试进程退出码：{exitCode}\n", allowAfterStop: true);
                StatusBarMessage = $"{TestStatusText}（退出码 {exitCode}）";
            }
        }
        catch (OperationCanceledException)
        {
            TryDeleteTempFile(eventsPath);
            TestRuns.Insert(0, new TestRunRecordViewModel(runId, DateTime.Now.ToString("HH:mm:ss"), "已取消（未完成）", 0, 0, "用户停止"));
            TestStatusText = "测试: 已取消（未完成）";
            if (_runSession.CompleteExited(sid, null))
            {
                AppendSessionOutput(sid, "\n>>> 已停止测试运行（未完成）。\n", allowAfterStop: true);
                StatusBarMessage = TestStatusText;
            }
        }
        catch (Exception ex)
        {
            TryDeleteTempFile(eventsPath);
            TestRuns.Insert(0, new TestRunRecordViewModel(runId, DateTime.Now.ToString("HH:mm:ss"), "失败", 0, 0, ex.Message));
            TestStatusText = $"测试运行失败：{ex.Message}";
            _runSession.CompleteFailed(sid, TestStatusText);
            AppendSessionOutput(sid, $"\n>>> 测试运行失败：{ex.Message}\n", allowAfterStop: true);
            StatusBarMessage = TestStatusText;
        }
        finally
        {
            IsProjectScriptRunning = false;
        }
    }

    private static IReadOnlyList<TestRunEventDto> ReadTestEvents(string path)
    {
        try
        {
            return File.Exists(path)
                ? TestProtocol.ParseEvents(File.ReadAllText(path, Encoding.UTF8))
                : [];
        }
        catch
        {
            return [];
        }
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 忽略临时文件清理失败
        }
    }

    private void ApplyTestRunResults(
        long sessionId,
        IReadOnlyList<TestRunEventDto> events,
        IReadOnlyList<string>? filters,
        string runId,
        int exitCode)
    {
        var summary = TestProtocol.Summarize(events);
        var caseEvents = events
            .Where(e => string.Equals(e.Kind, "case", StringComparison.Ordinal))
            .Where(e => !string.IsNullOrEmpty(e.CaseId))
            .GroupBy(e => e.CaseId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

        foreach (var row in TestCases)
        {
            if (caseEvents.TryGetValue(row.CaseId, out var ev))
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
                FilePath = _testEntryFilePath ?? "",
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

        TestRuns.Insert(0, new TestRunRecordViewModel(
            runId,
            DateTime.Now.ToString("HH:mm:ss"),
            summary.Status,
            summary.Passed,
            summary.Total,
            filters is null ? "全部用例" : $"筛选 {filters.Count} 项"));
        TestStatusText = $"测试: {summary.Status}（{summary.Passed}/{summary.Total} 通过）";
        AppendSessionOutput(sessionId, $">>> 测试结果：{summary.Status}，通过 {summary.Passed}/{summary.Total}\n");

        if (!summary.Complete)
        {
            AppendSessionOutput(sessionId, $">>> {summary.Error}\n");
        }
        else if (summary.Error is not null)
        {
            AppendSessionOutput(sessionId, $">>> {TestProtocol.StripAnsi(summary.Error)}\n");
        }
    }

} 
