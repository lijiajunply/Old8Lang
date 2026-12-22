using AvaloniaEdit.Document;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>
/// 调试会话同步协调器：处理 DAP 暂停事件、断点同步、断点行号漂移跟踪以及内联值快照推送/清理。
/// </summary>
public sealed class DebugSessionSyncService(
    DapClient dapClient,
    LspClient lspClient,
    DebugSessionViewModel debugSession,
    DebugSessionController debugSessionController,
    FileBreakpointSyncCoordinator breakpointSync,
    Func<string, DocumentTabViewModel?> findOpenTabByPath,
    Func<DapStackFrame, Task> selectDebugFrameAsync,
    Action<string> appendBuildLog,
    Action editorDecorationsChanged)
{
    public void ResetBreakpointSession() => breakpointSync.ResetSession();

    public async Task HandleDapStoppedAsync(DapStoppedEvent ev)
    {
        var sid = debugSession.ActiveSessionId;
        var detail = string.IsNullOrEmpty(ev.Description) ? ev.Reason : $"{ev.Reason} ({ev.Description})";
        if (sid > 0 && !debugSessionController.TryMarkPaused(sid, detail))
        {
            return;
        }

        await ClearInlineSnapshotAsync();
        debugSession.AdvancePauseGeneration();
        debugSession.Debug.ActiveThreadId = ev.ThreadId;

        try
        {
            if (ev.Reason.Equals("exception", StringComparison.OrdinalIgnoreCase) &&
                debugSession.Debug.SupportsExceptionInfo)
            {
                var exInfo = await dapClient.GetExceptionInfoAsync(ev.ThreadId);
                debugSession.Debug.ExceptionSummary = exInfo is null ? "" : $"{exInfo.ExceptionId}: {exInfo.Description}";
            }

            var frames = await dapClient.GetStackTraceAsync(ev.ThreadId);
            debugSession.Debug.CallStack.Clear();
            foreach (var f in frames) debugSession.Debug.CallStack.Add(f);

            if (frames.Count > 0)
            {
                await selectDebugFrameAsync(frames[0]);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            appendBuildLog($"[DAP] 处理暂停事件失败：{ex.Message}");
        }
    }

    public async Task SyncAllBreakpointsToDapAsync()
    {
        foreach (var group in debugSession.Debug.Breakpoints
                     .Where(b => DocumentClassifier.IsOld8Source(b.FilePath))
                     .GroupBy(b => b.FilePath, StringComparer.OrdinalIgnoreCase))
        {
            await SyncFileBreakpointsToDapAsync(group.Key);
        }

        if (debugSession.Debug.SupportsFunctionBreakpoints && debugSession.Debug.FunctionBreakpoints.Count > 0)
        {
            await dapClient.SetFunctionBreakpointsAsync([.. debugSession.Debug.FunctionBreakpoints]);
        }
    }

    public async Task SyncFileBreakpointsToDapAsync(string filePath)
    {
        await breakpointSync.RunAsync(filePath, async () =>
        {
            var all = debugSession.Debug.Breakpoints
                .Where(b => string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
                .OrderBy(b => b.Line).ToList();
            var conflictingLines = all.GroupBy(b => b.Line)
                .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
            var capabilities = dapClient.Capabilities;
            var (supported, requested) = BreakpointSyncPlanner.Plan(all, capabilities, conflictingLines);

            editorDecorationsChanged();
            var results = await dapClient.SetBreakpointsAsync(filePath, requested);
            return (supported, results, conflictingLines);
        }, response =>
        {
            BreakpointSyncPlanner.ApplyResults(response.supported, response.results, response.conflictingLines);
            editorDecorationsChanged();
        });
    }

    public async Task ResetSessionAsync(string token)
    {
        breakpointSync.ResetSession();
        await ClearInlineSnapshotAsync();
        debugSession.BeginSession(token);
    }

    public async Task ClearInlineSnapshotAsync()
    {
        var files = debugSession.ClearSnapshot();
        var token = string.IsNullOrWhiteSpace(debugSession.SessionToken) ? null : debugSession.SessionToken;
        var generation = debugSession.PauseGeneration;
        if (!lspClient.IsRunning || files.Length == 0)
        {
            return;
        }

        foreach (var file in files)
        {
            try
            {
                await lspClient.UpdateDebugSnapshotAsync(
                    file, 0, 0, null, clear: true,
                    sessionId: token, pauseGeneration: generation);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
                System.Diagnostics.Trace.TraceWarning("{0}", caughtException);
            }
        }
    }

    public async Task UpdateInlineSnapshotForFrameAsync(
        DapStackFrame frame,
        IReadOnlyDictionary<string, string> variables)
    {
        if (frame.SourcePath is not { } sourcePath || !DocumentClassifier.IsOld8Source(sourcePath))
        {
            return;
        }

        var tab = findOpenTabByPath(sourcePath);
        if (tab is null)
        {
            return;
        }

        var token = debugSession.SessionToken;
        var generation = debugSession.PauseGeneration;
        var version = tab.DocumentVersion;
        var stoppedLine = Math.Max(0, frame.Line - 1);
        var updated = await lspClient.UpdateDebugSnapshotAsync(
            sourcePath, frame.Id, stoppedLine, variables, clear: false,
            sessionId: token, pauseGeneration: generation, documentVersion: version);
        if (!updated)
        {
            return;
        }

        debugSession.RecordSnapshotFile(sourcePath);
        if (token != debugSession.SessionToken || generation != debugSession.PauseGeneration || !dapClient.IsConnected)
        {
            return;
        }

        var lineNumber = Math.Clamp(stoppedLine + 1, 1, tab.Document.LineCount);
        var line = tab.Document.GetLineByNumber(lineNumber);
        var stoppedRange = new LspRange(
            new LspPosition(stoppedLine, 0),
            new LspPosition(stoppedLine, line.Length));
        IReadOnlyList<LspInlineValue> values;
        try
        {
            values = await lspClient.RequestInlineValuesAsync(
                sourcePath,
                new LspRange(new LspPosition(0, 0), new LspPosition(stoppedLine, line.Length)),
                stoppedRange,
                frame.Id);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            return;
        }

        // 迟到响应或期间发生的编辑一律丢弃，避免把旧帧的值画到当前缓冲。
        if (token != debugSession.SessionToken || generation != debugSession.PauseGeneration ||
            tab.DocumentVersion != version || !ReferenceEquals(findOpenTabByPath(sourcePath), tab))
        {
            return;
        }

        var hints = new List<(int Offset, string Label)>();
        foreach (var value in values.Where(v => v.IsRuntimeValue))
        {
            var offset = GetDocumentOffset(tab.Document, value.Range.Start);
            hints.Add((offset, value.Text));
        }

        debugSession.ReplaceInlineHints(sourcePath, hints);
    }

    public void TrackBreakpointsAfterChange(DocumentTabViewModel tab, DocumentChangeEventArgs e)
    {
        if (e.RemovalLength == 0 && e.InsertionLength == 0) return;

        var breakpoints = debugSession.Debug.Breakpoints
            .Where(b => string.Equals(b.FilePath, tab.FilePath, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (breakpoints.Count == 0) return;

        var document = tab.Document;
        var firstChangedLine = document.GetLineByOffset(Math.Clamp(e.Offset, 0, document.TextLength)).LineNumber;
        var insertionEndLine = document.GetLineByOffset(
            Math.Clamp(e.Offset + e.InsertionLength, 0, document.TextLength)).LineNumber;
        var insertedLineCount = CountNewLines(e.InsertedText?.Text);
        var removedLineCount = CountNewLines(e.RemovedText?.Text);
        // 删除跨越多行时，改动区间必须覆盖被删掉的旧行，否则断点会被误判为“在改动之后”。
        var changedEndLine = BreakpointLineTracker.ComputeChangedEndLine(
            firstChangedLine, insertionEndLine, removedLineCount);
        var lineStart = document.GetLineByOffset(Math.Clamp(e.Offset, 0, document.TextLength));
        var insertionAtLineStart = e.Offset == lineStart.Offset;

        foreach (var breakpoint in breakpoints)
        {
            breakpoint.Line = Math.Clamp(
                BreakpointLineTracker.Adjust(
                    breakpoint.Line,
                    firstChangedLine,
                    changedEndLine,
                    insertedLineCount,
                    removedLineCount,
                    insertionAtLineStart),
                1,
                document.LineCount);
            breakpoint.State = BreakpointState.Pending;
            breakpoint.ActualLine = null;
            breakpoint.StatusMessage = null;
        }

        foreach (var group in breakpoints.GroupBy(b => b.Line).Where(group => group.Count() > 1))
            foreach (var breakpoint in group)
                breakpoint.StatusMessage = "多个断点已移动到同一行，请检查各自配置";

        if (dapClient.IsConnected)
        {
            _ = SyncBreakpointsAfterEditAsync(tab.FilePath);
        }
    }

    public async Task SyncBreakpointsAfterEditAsync(string filePath)
    {
        try
        {
            await SyncFileBreakpointsToDapAsync(filePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
        {
            appendBuildLog($"[DAP] 断点同步失败：{ex.Message}");
        }
    }

    private static int CountNewLines(string? text)
        => string.IsNullOrEmpty(text) ? 0 : text.Count(c => c == '\n');

    private static int GetDocumentOffset(TextDocument document, LspPosition position)
    {
        var lineNumber = Math.Clamp(position.Line + 1, 1, document.LineCount);
        var line = document.GetLineByNumber(lineNumber);
        var column = Math.Clamp(position.Character, 0, line.Length);
        return line.Offset + column;
    }
}
