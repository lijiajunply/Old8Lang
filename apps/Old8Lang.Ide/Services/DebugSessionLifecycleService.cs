using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Services;

internal interface IDebugSessionLifecycleHost
{
    ExecutionMode SelectedMode { get; }
    Func<Task<string?>>? ChooseDebugBackendForIlAsync { get; }
    WorkspaceState ActiveProjectContext { get; }
    IList<DocumentTabViewModel> OpenTabs { get; }
    DocumentTabViewModel? ActiveTab { get; set; }
    TestCaseRowViewModel? SelectedTestCase { get; }
    bool IsBottomDebugAreaVisible { get; set; }
    int BottomTabIndex { get; set; }
    string StatusBarMessage { get; set; }
    string TestStatusText { get; set; }

    Task OpenFileAsync(string filePath);
    ResolvedTestEntry? ResolveTestEntry();
    void AppendOutput(string text);
    void AppendBuildLog(string text);
    void ResetBreakpointVerification();
    void NotifyEditorDecorationsChanged();
    void RequestNavigateToLocation(string filePath, int line, int column);
}

/// <summary>
/// 承载 DAP 调试会话生命周期编排（启动、远程附加、继续/单步/停止、求值、栈帧与作用域加载及单例测试调试）。
/// </summary>
internal sealed class DebugSessionLifecycleService(
    DapClient dapClient,
    LspClient lspClient,
    WorkspaceService workspaceService,
    DebugSessionController debugSessionController,
    DebugSessionViewModel debugSessionViewModel,
    DebugSessionSyncService debugSessionSync,
    RunConfigurationService runConfigurationService,
    DocumentSaveService documentSaveService,
    TestExplorerViewModel testExplorer,
    IDebugSessionLifecycleHost host)
{
    private sealed record PendingTestDebug(string EventsPath, string RunId, TestCaseRowViewModel Row);

    private PendingTestDebug? _pendingTestDebug;

    private DebugViewModel Debug => debugSessionViewModel.Debug;

    public async Task StartDebugCoreAsync(string? entryOverride)
    {
        var debugMode = Debug.DebugMode;
        if (host.SelectedMode == ExecutionMode.Il)
        {
            var chosen = host.ChooseDebugBackendForIlAsync is null
                ? null
                : await host.ChooseDebugBackendForIlAsync();
            if (string.IsNullOrWhiteSpace(chosen))
            {
                Debug.StatusText = "已取消从 IL 启动源码调试；IL 仍可用运行、分析与错误定位。";
                host.StatusBarMessage = Debug.StatusText;
                return;
            }

            debugMode = string.Equals(chosen, "interpreter", StringComparison.OrdinalIgnoreCase)
                ? "interpreter"
                : "vm";
            host.StatusBarMessage = $"当前运行模式为 IL，本次临时使用 {debugMode} 启动源码调试。";
        }
        else if (string.IsNullOrWhiteSpace(debugMode))
        {
            debugMode = host.SelectedMode == ExecutionMode.Interpreter ? "interpreter" : "vm";
        }

        var sessionId = debugSessionController.TryBeginStart($"DAP ({debugMode})");
        if (sessionId is null) return;
        var sid = sessionId.Value;
        await debugSessionSync.ResetSessionAsync($"dap-{sid}");
        debugSessionViewModel.ActiveSessionId = sid;

        try
        {
            var (entryPath, error) = runConfigurationService.ResolveEntryForAction(entryOverride, projectEntryOnly: false);
            if (entryPath is null)
            {
                host.StatusBarMessage = error ?? "无法确定调试入口。";
                debugSessionController.CompleteFailed(sid, host.StatusBarMessage);
                return;
            }

            if (!DocumentClassifier.IsOld8Source(entryPath))
            {
                host.StatusBarMessage = "调试入口必须是 .old8 源码文件。";
                debugSessionController.CompleteFailed(sid, host.StatusBarMessage);
                return;
            }

            if (!await documentSaveService.SaveDirtyDocumentsBeforeActionAsync(entryPath))
            {
                debugSessionController.CompleteFailed(sid, host.StatusBarMessage);
                return;
            }

            (entryPath, error) = runConfigurationService.ResolveEntryForAction(entryOverride, projectEntryOnly: false);
            if (entryPath is null)
            {
                host.StatusBarMessage = error ?? "无法确定调试入口。";
                debugSessionController.CompleteFailed(sid, host.StatusBarMessage);
                return;
            }

            var workingDirectory = host.ActiveProjectContext.RootDirectory
                                   ?? workspaceService.Current.RootDirectory
                                   ?? Path.GetDirectoryName(entryPath);

            Debug.ClearRuntimeState();
            host.IsBottomDebugAreaVisible = true;
            host.BottomTabIndex = 1;

            var debugEnv = workspaceService.ResolveEnvironmentVariables(
                runConfigurationService.BuildCurrentRunConfig(entryPath),
                host.ActiveProjectContext);
            var caps = await dapClient.ConnectStdioAsync(workingDirectory, debugEnv);
            if (!debugSessionController.IsCurrentSession(sid)) return;
            Debug.ApplyCapabilities(caps);

            await debugSessionSync.SyncAllBreakpointsToDapAsync();
            await dapClient.LaunchAsync(
                entryPath,
                mode: debugMode,
                stopOnEntry: Debug.StopOnEntry,
                noDebug: Debug.NoDebug,
                cwd: workingDirectory,
                preprocessorSymbols: runConfigurationService.ParsePreprocessorSymbols());

            if (caps.SupportsConfigurationDoneRequest)
            {
                await dapClient.ConfigurationDoneAsync();
            }

            debugSessionController.TryMarkRunning(sid);
            host.StatusBarMessage = $"正在调试 ({debugMode})：{Path.GetFileName(entryPath)}";
        }
        catch (Exception ex) when (IsDapRecoverable(ex))
        {
            debugSessionController.CompleteFailed(sid, ex.Message);
            host.AppendOutput($"[DAP] {ex.Message}\n");
        }
    }

    public async Task AttachRemoteDebugAsync()
    {
        var sessionId = debugSessionController.TryBeginStart($"远程 {Debug.RemoteHost}:{Debug.RemotePort}");
        if (sessionId is null) return;
        var sid = sessionId.Value;
        await debugSessionSync.ResetSessionAsync($"dap-{sid}");
        debugSessionViewModel.ActiveSessionId = sid;

        try
        {
            Debug.ClearRuntimeState();

            var mappings = new List<DapPathMapping>();
            if (!string.IsNullOrWhiteSpace(workspaceService.Current.RootDirectory) &&
                !string.IsNullOrWhiteSpace(Debug.RemoteRootPath))
            {
                mappings.Add(new DapPathMapping(workspaceService.Current.RootDirectory, Debug.RemoteRootPath));
            }

            var caps = await dapClient.ConnectTcpAsync(Debug.RemoteHost, Debug.RemotePort, mappings);
            if (!debugSessionController.IsCurrentSession(sid)) return;
            Debug.ApplyCapabilities(caps);
            await debugSessionSync.SyncAllBreakpointsToDapAsync();

            var (entryPath, _) = runConfigurationService.ResolveCurrentEntry();
            await dapClient.AttachAsync(
                entryPath is not null ? dapClient.MapLocalToRemote(entryPath) : null,
                string.IsNullOrWhiteSpace(Debug.RemoteAuthToken) ? null : Debug.RemoteAuthToken,
                Debug.StopOnEntry);

            if (caps.SupportsConfigurationDoneRequest)
            {
                await dapClient.ConfigurationDoneAsync();
            }

            debugSessionController.TryMarkRunning(sid);
            host.StatusBarMessage = $"已附加到远程 {Debug.RemoteHost}:{Debug.RemotePort}";
        }
        catch (Exception ex) when (IsDapRecoverable(ex))
        {
            debugSessionController.CompleteFailed(sid, ex.Message);
        }
    }

    public async Task DebugSelectedTestAsync()
    {
        if (host.SelectedTestCase is null)
        {
            host.StatusBarMessage = "请先在测试列表中选中一个用例，再启动 DAP 测试调试。";
            return;
        }

        var resolved = host.ResolveTestEntry();
        if (resolved is null)
        {
            host.StatusBarMessage = "未配置可调试的 test 脚本入口。";
            return;
        }

        var testFile = resolved.Value.FilePath;
        var row = host.SelectedTestCase;
        if (row.Line <= 0)
        {
            host.StatusBarMessage = "动态发现的用例无法在静态测试树中启动单例调试，请先静态定义该用例。";
            return;
        }

        var sessionId = debugSessionController.TryBeginStart($"DAP 测试：{row.Name}");
        if (sessionId is null) return;

        var sid = sessionId.Value;
        await debugSessionSync.ResetSessionAsync($"dap-{sid}");
        debugSessionViewModel.ActiveSessionId = sid;
        try
        {
            if (!await documentSaveService.SaveDirtyDocumentsBeforeActionAsync(testFile))
            {
                debugSessionController.CompleteFailed(sid, host.StatusBarMessage);
                return;
            }

            var root = host.ActiveProjectContext.RootDirectory;
            if (string.IsNullOrWhiteSpace(root))
            {
                root = Path.GetDirectoryName(testFile) ?? Directory.GetCurrentDirectory();
            }

            Debug.ClearRuntimeState();
            host.IsBottomDebugAreaVisible = true;
            host.BottomTabIndex = 4;

            var debugEnv = workspaceService.ResolveEnvironmentVariables(
                runConfigurationService.BuildCurrentRunConfig(testFile),
                host.ActiveProjectContext);
            var caps = await dapClient.ConnectStdioAsync(root, debugEnv);
            if (!debugSessionController.IsCurrentSession(sid)) return;
            Debug.ApplyCapabilities(caps);
            await debugSessionSync.SyncAllBreakpointsToDapAsync();

            var runId = $"test-debug-{DateTime.Now:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
            var eventsPath = Path.Combine(Path.GetTempPath(), $"old8lang-{runId}.jsonl");
            _pendingTestDebug = new PendingTestDebug(eventsPath, runId, row);
            await dapClient.LaunchAsync(
                testFile,
                mode: "interpreter",
                stopOnEntry: Debug.StopOnEntry,
                noDebug: false,
                cwd: root,
                preprocessorSymbols: runConfigurationService.ParsePreprocessorSymbols(),
                testFilter: [row.CaseId],
                testEvents: eventsPath,
                testRunId: runId);
            if (caps.SupportsConfigurationDoneRequest)
            {
                await dapClient.ConfigurationDoneAsync();
            }

            debugSessionController.TryMarkRunning(sid);
            host.StatusBarMessage = $"正在调试测试 ({row.Suite} > {row.Name})";
        }
        catch (Exception ex) when (IsDapRecoverable(ex))
        {
            _pendingTestDebug = null;
            debugSessionController.CompleteFailed(sid, ex.Message);
            host.AppendOutput($"[DAP 测试] {ex.Message}\n");
        }
    }

    public void ProcessPendingTestDebug()
    {
        var pending = _pendingTestDebug;
        _pendingTestDebug = null;
        if (pending is null) return;

        var (statusText, outputLine) = testExplorer.ProcessPendingDebug(
            pending.RunId, pending.Row, pending.EventsPath);
        host.TestStatusText = statusText;
        host.AppendOutput(outputLine);
    }

    public async Task ContinueAsync()
    {
        if (!dapClient.IsConnected || !debugSessionController.TryBeginContinue(debugSessionViewModel.ActiveSessionId)) return;
        await debugSessionSync.ClearInlineSnapshotAsync();
        Debug.ClearRuntimeState();
        await dapClient.ContinueAsync(Debug.ActiveThreadId);
        host.NotifyEditorDecorationsChanged();
    }

    public async Task PauseAsync()
    {
        if (!dapClient.IsConnected || !debugSessionController.Snapshot.CanPause) return;
        await dapClient.PauseAsync(Debug.ActiveThreadId);
    }

    public async Task StepOverAsync()
    {
        if (!dapClient.IsConnected || !debugSessionController.Snapshot.CanStep) return;
        await debugSessionSync.ClearInlineSnapshotAsync();
        await dapClient.StepOverAsync(Debug.ActiveThreadId);
    }

    public async Task StepInAsync()
    {
        if (!dapClient.IsConnected || !debugSessionController.Snapshot.CanStep) return;
        await debugSessionSync.ClearInlineSnapshotAsync();
        await dapClient.StepInAsync(Debug.ActiveThreadId);
    }

    public async Task StepOutAsync()
    {
        if (!dapClient.IsConnected || !debugSessionController.Snapshot.CanStep) return;
        await debugSessionSync.ClearInlineSnapshotAsync();
        await dapClient.StepOutAsync(Debug.ActiveThreadId);
    }

    public async Task StopDebugAsync()
    {
        var sid = debugSessionController.TryRequestStop();
        if (sid is null) return;
        try
        {
            debugSessionSync.ResetBreakpointSession();
            await debugSessionSync.ClearInlineSnapshotAsync();
            await dapClient.DisconnectAsync(terminateDebuggee: true);
        }
        finally
        {
            debugSessionController.CompleteExited(sid.Value);
            ProcessPendingTestDebug();
            Debug.ValueDiffTracker.Reset();
            Debug.ClearRuntimeState();
            host.ResetBreakpointVerification();
            host.NotifyEditorDecorationsChanged();
        }
    }

    public async Task EvaluateWatchAsync()
    {
        if (!dapClient.IsConnected || !debugSessionController.Snapshot.CanEvaluate || string.IsNullOrWhiteSpace(Debug.WatchExpression))
        {
            return;
        }

        try
        {
            var res = await dapClient.EvaluateAsync(Debug.WatchExpression, Debug.SelectedFrame?.Id);
            Debug.WatchResult = string.IsNullOrEmpty(res.Type) ? res.Result : $"{res.Result} ({res.Type})";
        }
        catch (Exception ex) when (IsDapRecoverable(ex))
        {
            Debug.WatchResult = $"求值失败：{ex.Message}";
        }
    }

    public async Task RefreshAllWatchesAsync()
    {
        if (!dapClient.IsConnected || !debugSessionController.Snapshot.CanEvaluate)
        {
            return;
        }

        var frameId = Debug.SelectedFrame?.Id;
        foreach (var item in Debug.WatchItems.ToArray())
        {
            try
            {
                var res = await dapClient.EvaluateAsync(item.Expression, frameId);
                item.HasChanged = !string.IsNullOrEmpty(item.Value)
                    && item.Value != "<等待求值>"
                    && !string.Equals(item.Value, res.Result, StringComparison.Ordinal);
                item.Value = res.Result;
                item.Type = res.Type ?? "";
                item.VariablesReference = res.VariablesReference;
                item.IsError = false;
            }
            catch (Exception ex) when (IsDapRecoverable(ex))
            {
                item.Value = $"错误: {ex.Message}";
                item.Type = "";
                item.VariablesReference = 0;
                item.IsError = true;
                item.HasChanged = false;
            }
        }
    }

    public async Task EvaluateDebugReplAsync()
    {
        var expr = Debug.DebugReplInput?.Trim();
        if (string.IsNullOrWhiteSpace(expr)) return;
        Debug.ReplHistory.Record(expr);
        Debug.DebugReplInput = "";
        Debug.AppendDebugConsole($"> {expr}");

        if (!dapClient.IsConnected || !debugSessionController.Snapshot.CanEvaluate)
        {
            Debug.AppendDebugConsole("  [未暂停或未连接调试器]");
            return;
        }

        try
        {
            var res = await dapClient.EvaluateAsync(expr, Debug.SelectedFrame?.Id);
            var formatted = string.IsNullOrEmpty(res.Type) ? res.Result : $"{res.Result} ({res.Type})";
            Debug.AppendDebugConsole($"  = {formatted}");
        }
        catch (Exception ex) when (IsDapRecoverable(ex))
        {
            Debug.AppendDebugConsole($"  ! {ex.Message}");
        }
    }

    public async Task<DapEvaluateResult?> EvaluateDataTipAsync(string expression)
    {
        if (!dapClient.IsConnected || !debugSessionController.Snapshot.CanEvaluate || string.IsNullOrWhiteSpace(expression))
        {
            return null;
        }

        try
        {
            return await dapClient.EvaluateAsync(expression.Trim(), Debug.SelectedFrame?.Id);
        }
        catch (Exception ex) when (IsDapRecoverable(ex))
        {
            return null;
        }
    }

    public async Task RunToCursorAsync(string filePath, int line)
    {
        if (!dapClient.IsConnected || !debugSessionController.Snapshot.CanContinue || line <= 0)
        {
            return;
        }

        var existing = Debug.Breakpoints.Any(bp =>
            string.Equals(bp.FilePath, filePath, StringComparison.OrdinalIgnoreCase) && bp.Line == line);
        Debug.RunToCursorTracker.Arm(filePath, line, existing);
        if (!existing)
        {
            Debug.Breakpoints.Add(new BreakpointItemViewModel
            {
                FilePath = filePath,
                Line = line,
                Enabled = true
            });
            await debugSessionSync.SyncAllBreakpointsToDapAsync();
        }

        await ContinueAsync();
    }

    public async Task DebugIlExceptionWithVmAsync(IlExceptionFrame frame)
    {
        if (!File.Exists(frame.FilePath))
        {
            host.StatusBarMessage = $"无法定位源码文件：{frame.FilePath}";
            return;
        }

        await host.OpenFileAsync(frame.FilePath);
        host.RequestNavigateToLocation(frame.FilePath, frame.Line, Math.Max(1, frame.Column));
        var hasBp = Debug.Breakpoints.Any(bp =>
            string.Equals(bp.FilePath, frame.FilePath, StringComparison.OrdinalIgnoreCase) && bp.Line == frame.Line);
        if (!hasBp)
        {
            Debug.Breakpoints.Add(new BreakpointItemViewModel
            {
                FilePath = frame.FilePath,
                Line = frame.Line,
                Enabled = true
            });
        }

        Debug.DebugMode = "vm";
        await StartDebugCoreAsync(entryOverride: frame.FilePath);
    }

    public async Task SelectDebugFrameAsync(DapStackFrame frame)
    {
        Debug.SelectedFrame = frame;
        Debug.IsViewingHistoryFrame = Debug.CallStack.Count > 0 && Debug.CallStack[0].Id != frame.Id;
        Debug.CurrentInstructionPointer = frame.InstructionPointerReference ?? "";
        Debug.ScopesAndVariables.Clear();
        Debug.FlatVariables.Clear();
        Debug.Disassembly.Clear();
        Debug.ValueDiffTracker.BeginPauseSnapshot($"{frame.Name}@{frame.SourcePath ?? ""}");

        // 清理已命中的 Run-to-Cursor 一次性临时断点
        if (Debug.RunToCursorTracker.Consume() is { } tempBp &&
            Debug.RunToCursorTracker.ShouldRemoveOnConsume(tempBp))
        {
            var toRemove = Debug.Breakpoints.FirstOrDefault(bp =>
                string.Equals(bp.FilePath, tempBp.FilePath, StringComparison.OrdinalIgnoreCase) && bp.Line == tempBp.Line);
            if (toRemove is not null)
            {
                Debug.Breakpoints.Remove(toRemove);
                await debugSessionSync.SyncAllBreakpointsToDapAsync();
            }
        }

        if (!string.IsNullOrWhiteSpace(frame.SourcePath) && File.Exists(frame.SourcePath))
        {
            await host.OpenFileAsync(frame.SourcePath);
            host.RequestNavigateToLocation(frame.SourcePath, frame.Line, Math.Max(1, frame.Column));
            host.NotifyEditorDecorationsChanged();
        }
        else if (frame.SourceReference > 0 && dapClient.IsConnected)
        {
            try
            {
                var remoteSource = await dapClient.FetchSourceAsync(frame.SourceReference);
                if (remoteSource is not null)
                {
                    var virtualPath = $"[只读源码 #{frame.SourceReference}] {frame.SourceName ?? "remote.old8"}";
                    var tab = host.OpenTabs.FirstOrDefault(t => t.FilePath == virtualPath);
                    if (tab is null)
                    {
                        tab = new DocumentTabViewModel(virtualPath, remoteSource, isReadOnly: true);
                        host.OpenTabs.Add(tab);
                    }

                    host.ActiveTab = tab;
                    host.RequestNavigateToLocation(virtualPath, frame.Line, Math.Max(1, frame.Column));
                    host.NotifyEditorDecorationsChanged();
                }
            }
            catch (Exception ex) when (IsDapRecoverable(ex))
            {
                host.AppendBuildLog($"[DAP] 读取远程栈帧源码失败：{ex.Message}");
            }
        }

        if (!dapClient.IsConnected) return;

        var inlineSnapshot = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            var scopes = await dapClient.GetScopesAsync(frame.Id);
            foreach (var scope in scopes)
            {
                var scopeNode = new VariableTreeItemViewModel
                {
                    Name = scope.Name,
                    Value = "",
                    VariablesReference = scope.VariablesReference
                };

                var vars = await dapClient.GetVariablesAsync(scope.VariablesReference);
                foreach (var v in vars)
                {
                    var changed = Debug.ValueDiffTracker.RecordAndCheckChanged($"{scope.Name}.{v.Name}", v.Value);
                    scopeNode.Children.Add(new VariableTreeItemViewModel
                    {
                        Name = v.Name,
                        Value = v.Value,
                        Type = v.Type,
                        VariablesReference = v.VariablesReference,
                        HasChanged = changed
                    });
                    inlineSnapshot.TryAdd(v.Name, v.Value);
                }

                Debug.ScopesAndVariables.Add(scopeNode);
            }

            Debug.RefreshFlatVariables();
            await RefreshAllWatchesAsync();
        }
        catch (Exception ex) when (IsDapRecoverable(ex))
        {
            host.AppendBuildLog($"[DAP] 加载作用域或变量失败：{ex.Message}");
        }

        if (Debug.SupportsDisassemble && !string.IsNullOrWhiteSpace(frame.InstructionPointerReference))
        {
            try
            {
                var insts = await dapClient.DisassembleAsync(frame.InstructionPointerReference, 40);
                foreach (var i in insts) Debug.Disassembly.Add(i);
            }
            catch (Exception ex) when (IsDapRecoverable(ex))
            {
                host.AppendBuildLog($"[DAP] 加载反汇编失败：{ex.Message}");
            }
        }

        try
        {
            if (lspClient.IsRunning && frame.SourcePath is { } inlineSourcePath &&
                DocumentClassifier.IsOld8Source(inlineSourcePath) && File.Exists(inlineSourcePath))
            {
                await debugSessionSync.UpdateInlineSnapshotForFrameAsync(frame, inlineSnapshot);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException)
        {
            host.AppendBuildLog($"[DAP] 更新调试内联快照失败：{ex.Message}");
        }

        host.NotifyEditorDecorationsChanged();
    }

    private static bool IsDapRecoverable(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException
            or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException
            or HttpRequestException or InvalidOperationException or ArgumentException;
}
