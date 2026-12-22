using Avalonia.Threading;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>文档文本变更编排所需的宿主状态与回调。</summary>
public interface IDocumentEditHost
{
    DocumentTabViewModel? ActiveTab { get; }
    string PreprocessorSymbolsText { get; }
    void RecordNavigationEdit(string filePath, int line, int column, NavigationSelection? selection);
    NavigationSelection? CaptureTabSelection(DocumentTabViewModel tab);
    void ClearRunDiagnostic();
    void RebuildProblemsList();
    void NotifyDecorationsChanged();
    void UpdateStaleState();
    void CheckSourceHash(string text);
    void ScheduleLocalDocumentRefresh(DocumentTabViewModel tab);
}

/// <summary>
/// 文档文本变更编排：脏标记/版本递增、装饰与诊断失效、LSP 文档同步、结构化文档刷新调度，
/// 以及延迟请求 AST 快照刷新。
/// </summary>
public sealed class DocumentEditService(
    LspClient lspClient,
    LspDocumentDecorationsService lspDecorations,
    AstViewModel ast,
    DebugSessionViewModel debugSession,
    IDocumentEditHost host,
    Action<string> appendBuildLog)
{
    private CancellationTokenSource? _astDebounceCts;

    public void CancelPending() => _astDebounceCts?.Cancel();

    public void OnActiveDocumentTextChanged(DocumentTabViewModel tab)
    {
        if (tab.IsReadOnly) return;
        tab.IsDirty = true;
        tab.DocumentVersion++;
        lspDecorations.InvalidateDocumentChange(tab.FilePath);
        host.RecordNavigationEdit(
            tab.FilePath,
            Math.Max(1, tab.CaretLine),
            Math.Max(1, tab.CaretColumn),
            host.CaptureTabSelection(tab));
        debugSession.InvalidateInlineHintsForFile(tab.FilePath);
        host.ClearRunDiagnostic();
        if (tab.IsOld8File && tab.Diagnostics.Count > 0)
        {
            tab.ApplyLspDiagnostics([]);
            host.RebuildProblemsList();
            host.NotifyDecorationsChanged();
        }

        host.UpdateStaleState();
        host.CheckSourceHash(tab.Document.Text);

        // 文档同步立即排队，不跟 AST 分析共用延迟；排队顺序保证服务端看到递增版本。
        if (tab.IsOld8File && lspClient.IsRunning)
        {
            _ = SyncDocumentChangeAsync(tab.FilePath, tab.Document.Text, tab.DocumentVersion);
        }

        if (tab.IsStructuredDocument)
        {
            host.ScheduleLocalDocumentRefresh(tab);
        }

        _astDebounceCts?.Cancel();
        if (!tab.IsOld8File)
        {
            return;
        }

        _astDebounceCts = new CancellationTokenSource();
        var ct = _astDebounceCts.Token;
        var astVersion = tab.DocumentVersion;
        var astPath = tab.FilePath;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(180, ct);
                if (!lspClient.IsRunning || ct.IsCancellationRequested)
                {
                    return;
                }

                var snapshot = await lspClient.RequestAstAsync(
                    astPath,
                    astVersion,
                    preprocessorSignature: host.PreprocessorSymbolsText,
                    ct: ct);

                if (!ct.IsCancellationRequested)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (ReferenceEquals(host.ActiveTab, tab) &&
                            tab.DocumentVersion == astVersion && tab.IsOld8File)
                        {
                            ast.ApplySnapshot(snapshot);
                        }
                    });
                }
            }
            catch (OperationCanceledException caughtException)
            {
                System.Diagnostics.Trace.TraceWarning("{0}", caughtException);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
                appendBuildLog($"[AST] 刷新失败：{ex.Message}");
            }
        }, ct);
    }

    private async Task SyncDocumentChangeAsync(string path, string text, int version)
    {
        try
        {
            await lspClient.DidChangeAsync(path, text, version);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            appendBuildLog($"[LSP] 文档同步失败：{ex.Message}");
        }
    }
}
