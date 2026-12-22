using System.Collections.ObjectModel;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>
/// 语言服务器会话与文档智能编排：启动/重启 LSP、推送项目配置与索引状态，
/// 并刷新当前打开的 .old8 文档的 AST 快照、文档大纲与光标符号上下文。
/// </summary>
public sealed class LspDocumentSessionService(
    LspClient lspClient,
    AstViewModel ast,
    ObservableCollection<LspDocumentSymbol> documentOutline,
    Func<DocumentTabViewModel?> activeTabProvider,
    Func<string> preprocessorSymbolsProvider,
    Action<string> setLspStatusText,
    Action<string> appendBuildLog,
    Action onLspStarted,
    Func<Task> pushProjectConfigurationAsync,
    Func<Task> refreshWorkspaceIndexStatusAsync,
    Action<string> setCurrentSymbolName,
    Action<int, int> updateCaretContext)
{
    public async Task EnsureStartedAsync(string? rootDir, bool forceRestart = false)
    {
        if (lspClient.IsRunning && !forceRestart) return;
        try
        {
            setLspStatusText("LSP: 启动中...");
            await lspClient.StartAsync(rootDir);
            setLspStatusText("LSP: 已连接");
            appendBuildLog($"[LSP] 已启动语言服务器 (root={rootDir ?? "<single-file>"})");
            onLspStarted();
            await pushProjectConfigurationAsync();
            await refreshWorkspaceIndexStatusAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            setLspStatusText("LSP: 启动失败");
            appendBuildLog($"[LSP] 启动失败：{ex.Message}");
        }
    }

    public async Task RefreshActiveDocumentIntelligenceAsync(DocumentTabViewModel tab)
    {
        if (tab.IsReadOnly) return;
        if (!tab.IsOld8File)
        {
            if (ReferenceEquals(activeTabProvider(), tab))
            {
                ast.SetUnsupportedFile(tab.Title);
                documentOutline.Clear();
                setCurrentSymbolName("");
            }

            return;
        }

        if (!lspClient.IsRunning)
        {
            if (ReferenceEquals(activeTabProvider(), tab))
            {
                ast.ApplySnapshot(null);
            }

            return;
        }

        try
        {
            var snapshot = await lspClient.RequestAstAsync(
                tab.FilePath,
                tab.DocumentVersion,
                preprocessorSignature: preprocessorSymbolsProvider());
            if (ReferenceEquals(activeTabProvider(), tab))
            {
                ast.ApplySnapshot(snapshot);
            }

            var symbols = await lspClient.RequestDocumentSymbolsAsync(tab.FilePath);
            if (ReferenceEquals(activeTabProvider(), tab))
            {
                documentOutline.Clear();
                foreach (var symbol in symbols)
                {
                    documentOutline.Add(symbol);
                }

                updateCaretContext(tab.CaretLine, tab.CaretColumn);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            appendBuildLog($"[LSP] 刷新文档智能失败：{ex.Message}");
        }
    }
}
