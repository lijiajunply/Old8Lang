using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Runner;
using Old8Lang.Ide.Core.Testing;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>测试运行编排所需的宿主状态与界面回调。</summary>
public interface ITestRunHost
{
    IReadOnlyList<DocumentTabViewModel> OpenTabs { get; }
    WorkspaceState ActiveProjectContext { get; }
    Task<bool>? ConfirmSaveAndRun(string label);
    Task SaveTabAsync(DocumentTabViewModel tab);
    CancellationTokenSource? RunCts { get; set; }
    void ClearOutput();
    void ShowTestsBottomPanel();
    bool IsProjectScriptRunning { get; set; }
    ProjectScriptEntry? ActiveProjectScript { get; set; }
    string TestStatusText { get; set; }
    string StatusBarMessage { get; set; }
    void AppendSessionOutput(long sessionId, string text, bool allowAfterStop = false);
    RunConfiguration BuildCurrentRunConfig(string? entryOverride);
    string? TestEntryFilePath { get; set; }
    ResolvedTestEntry? ResolveTestEntry();
}

/// <summary>
/// 测试进程运行编排：保存项目配置/测试入口、启动测试脚本进程、收集事件流并回填测试用例状态。
/// </summary>
public sealed class TestRunCoordinator(
    ProcessRunnerService runnerService,
    WorkspaceService workspaceService,
    ExecutionSessionController runSession,
    TestExplorerViewModel testExplorer,
    ITestRunHost host)
{
    public async Task RunAsync(IReadOnlyList<string>? filters)
    {
        var resolved = host.ResolveTestEntry();
        if (resolved is null)
        {
            host.TestStatusText = "测试: 未配置指向现存 .old8 文件的 test 脚本；可在 o8package.json 的 scripts 添加 \"test\": \"run tests/test_main.old8\"";
            host.StatusBarMessage = host.TestStatusText;
            return;
        }

        var entry = resolved.Value.Entry;
        var testFilePath = resolved.Value.FilePath;
        host.TestEntryFilePath = testFilePath;
        var activeContext = host.ActiveProjectContext;

        var configTab = host.OpenTabs.FirstOrDefault(t =>
            t.IsProjectConfig &&
            !string.IsNullOrWhiteSpace(activeContext.ConfigFilePath) &&
            string.Equals(t.FilePath, activeContext.ConfigFilePath, StringComparison.OrdinalIgnoreCase));
        if (configTab is { IsDirty: true })
        {
            if (configTab.CheckExternalModification())
            {
                host.StatusBarMessage = "项目配置已被外部修改，已中止测试运行；请先重载或覆盖保存。";
                return;
            }

            var confirmConfig = host.ConfirmSaveAndRun("测试");
            if (confirmConfig is not null && !await confirmConfig)
            {
                return;
            }

            try
            {
                await host.SaveTabAsync(configTab);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
                host.StatusBarMessage = $"保存配置失败：{ex.Message}，已中止测试运行。";
                return;
            }
        }

        var testTab = host.OpenTabs.FirstOrDefault(t =>
            string.Equals(t.FilePath, testFilePath, StringComparison.OrdinalIgnoreCase));
        if (testTab is { IsDirty: true })
        {
            var confirmTest = host.ConfirmSaveAndRun(testTab.Title);
            if (confirmTest is not null && !await confirmTest)
            {
                return;
            }

            try
            {
                await host.SaveTabAsync(testTab);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
                host.StatusBarMessage = $"保存测试入口失败：{ex.Message}，已中止测试运行。";
                return;
            }
        }

        var sessionLabel = filters is null ? "测试（全部）" : $"测试（{filters.Count} 个用例）";
        var sessionId = runSession.TryBeginStart(sessionLabel);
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
            host.RunCts?.Cancel();
            host.RunCts = new CancellationTokenSource();
            var ct = host.RunCts.Token;

            host.ClearOutput();
            host.ShowTestsBottomPanel();
            host.IsProjectScriptRunning = true;
            host.ActiveProjectScript = entry;
            host.TestStatusText = filters is null
                ? "测试: 运行全部用例..."
                : $"测试: 运行筛选的 {filters.Count} 个用例...";
            host.StatusBarMessage = host.TestStatusText;

            if (!runSession.TryMarkRunning(sid))
            {
                runSession.CompleteExited(sid, null);
                return;
            }

            var commandUsesEnvFile = ProjectScriptIndex.CommandDeclaresEnvFile(entry.Command);
            var envVars = commandUsesEnvFile
                ? null
                : workspaceService.ResolveEnvironmentVariables(host.BuildCurrentRunConfig(null), activeContext);
            host.AppendSessionOutput(sid, $">>> {(commandUsesEnvFile ? "(脚本显式 --env，跳过 IDE 环境注入) " : "")}run {entry.Name}");
            var projectRoot = activeContext.RootDirectory ?? string.Empty;

            var exitCode = await runnerService.RunScriptAsync(
                entry.Name,
                projectRoot,
                extraArgs: extraArgs,
                environmentVariables: envVars,
                onOutput: line => host.AppendSessionOutput(sid, line + "\n"),
                onError: line => host.AppendSessionOutput(sid, "[stderr] " + line + "\n"),
                cancellationToken: ct);

            var events = TestRunEventReader.Read(eventsPath);
            TestRunEventReader.TryDelete(eventsPath);
            ApplyTestRunResults(sid, events, filters, runId, exitCode);

            if (runSession.CompleteExited(sid, exitCode))
            {
                host.AppendSessionOutput(sid, $"\n>>> 测试进程退出码：{exitCode}\n", allowAfterStop: true);
                host.StatusBarMessage = $"{host.TestStatusText}（退出码 {exitCode}）";
            }
        }
        catch (OperationCanceledException)
        {
            TestRunEventReader.TryDelete(eventsPath);
            testExplorer.RecordRun(runId, "已取消（未完成）", 0, 0, "用户停止");
            host.TestStatusText = "测试: 已取消（未完成）";
            if (runSession.CompleteExited(sid, null))
            {
                host.AppendSessionOutput(sid, "\n>>> 已停止测试运行（未完成）。\n", allowAfterStop: true);
                host.StatusBarMessage = host.TestStatusText;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
        {
            TestRunEventReader.TryDelete(eventsPath);
            testExplorer.RecordRun(runId, "失败", 0, 0, ex.Message);
            host.TestStatusText = $"测试运行失败：{ex.Message}";
            runSession.CompleteFailed(sid, host.TestStatusText);
            host.AppendSessionOutput(sid, $"\n>>> 测试运行失败：{ex.Message}\n", allowAfterStop: true);
            host.StatusBarMessage = host.TestStatusText;
        }
        finally
        {
            host.IsProjectScriptRunning = false;
        }
    }

    private void ApplyTestRunResults(
        long sessionId,
        IReadOnlyList<TestRunEventDto> events,
        IReadOnlyList<string>? filters,
        string runId,
        int exitCode)
    {
        var summary = testExplorer.ApplyRunResults(events, filters, runId, host.TestEntryFilePath, exitCode, out var statusText);
        host.TestStatusText = statusText;
        host.AppendSessionOutput(sessionId, $">>> 测试结果：{summary.Status}，通过 {summary.Passed}/{summary.Total}\n");

        if (!summary.Complete)
        {
            host.AppendSessionOutput(sessionId, $">>> {summary.Error}\n");
        }
        else if (summary.Error is not null)
        {
            host.AppendSessionOutput(sessionId, $">>> {TestProtocol.StripAnsi(summary.Error)}\n");
        }
    }
}
