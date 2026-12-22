using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>DAP 请求可恢复异常的统一判定（连接中断、超时、取消、参数/状态异常等）。</summary>
internal static class DapRecoverableErrors
{
    public static bool IsRecoverable(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException
            or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException
            or HttpRequestException or InvalidOperationException or ArgumentException;
}

/// <summary>
/// 承载暂停期间的调试检查：监视表达式、调试控制台 REPL、数据提示求值，以及栈帧切换时的
/// 源码定位、作用域/变量/反汇编加载与内联快照更新。
/// </summary>
internal sealed class DebugInspectionService(
    DapClient dapClient,
    LspClient lspClient,
    DebugSessionController debugSessionController,
    DebugSessionViewModel debugSessionViewModel,
    DebugSessionSyncService debugSessionSync,
    IDebugSessionLifecycleHost host)
{
    private DebugViewModel Debug => debugSessionViewModel.Debug;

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

    private static bool IsDapRecoverable(Exception ex) => DapRecoverableErrors.IsRecoverable(ex);
}
