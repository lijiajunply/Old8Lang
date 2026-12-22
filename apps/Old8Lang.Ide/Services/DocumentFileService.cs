using System.Collections.ObjectModel;
using System.Text;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>文档打开/关闭/另存/重载编排所需的宿主状态与回调。</summary>
public interface IDocumentFileHost
{
    ObservableCollection<DocumentTabViewModel> OpenTabs { get; }
    DocumentTabViewModel? ActiveTab { get; set; }
    string StatusBarMessage { get; set; }
    string WorkspaceTitle { get; set; }
    void AttachTabBehaviors(DocumentTabViewModel tab);
    void RefreshLocalDocumentState(DocumentTabViewModel tab);
    void RefreshFormAfterTextChange(DocumentTabViewModel tab);
    void RecordRecentFile(string filePath);
    void InvalidateDocumentDecorations(string filePath);
    void RebuildProblemsList();
    Task RefreshProjectInspectionAfterBufferClosedAsync(DocumentTabViewModel tab);
    Task SaveActiveDocumentAsync();
    Task<(bool Abort, string? SkipReason, string? AbortMessage)> PrepareSaveFormattingAsync(DocumentTabViewModel tab);
}

/// <summary>
/// 文档生命周期编排：打开文件、另存为、重载/强制保存、关闭标签页，协调工作区、LSP 注册与文档智能刷新。
/// </summary>
public sealed class DocumentFileService(
    WorkspaceService workspaceService,
    LspClient lspClient,
    LspDocumentSessionService lspDocumentSession,
    DocumentSaveService documentSaveService,
    IDocumentFileHost host)
{
    public async Task OpenFileAsync(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
        {
            host.StatusBarMessage = $"文件不存在：{fullPath}";
            return;
        }

        var existing = host.OpenTabs.FirstOrDefault(t => string.Equals(t.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            host.ActiveTab = existing;
            host.RecordRecentFile(fullPath);
            return;
        }

        if (workspaceService.Current.Kind == WorkspaceKind.None)
        {
            workspaceService.OpenSingleFile(fullPath);
            host.WorkspaceTitle = $"单文件：{Path.GetFileName(fullPath)}";
        }

        var content = await File.ReadAllTextAsync(fullPath, Encoding.UTF8);
        var tab = new DocumentTabViewModel(fullPath, content, workspaceRoot: workspaceService.Current.RootDirectory);
        host.AttachTabBehaviors(tab);
        host.OpenTabs.Add(tab);
        host.ActiveTab = tab;

        if (tab.IsOld8File)
        {
            await lspDocumentSession.EnsureStartedAsync(workspaceService.Current.RootDirectory);
            if (lspClient.IsRunning)
            {
                await lspClient.DidOpenAsync(tab.FilePath, content, tab.DocumentVersion);
                tab.IsLspOpened = true;
            }
        }

        host.RefreshLocalDocumentState(tab);
        await lspDocumentSession.RefreshActiveDocumentIntelligenceAsync(tab);
        host.RecordRecentFile(fullPath);
        host.StatusBarMessage = $"已打开：{fullPath}";
    }

    public async Task SaveActiveDocumentAsync()
    {
        if (host.ActiveTab is null || host.ActiveTab.IsReadOnly) return;
        var tab = host.ActiveTab;
        if (tab.CheckExternalModification())
        {
            tab.LocalStatusMessage = "磁盘文件已被外部修改，已暂停保存；请重载磁盘版本或覆盖保存。";
            host.StatusBarMessage = $"{tab.Title} 存在外部修改冲突，草稿保留在缓冲区。";
            return;
        }

        try
        {
            var formatOutcome = await host.PrepareSaveFormattingAsync(tab);
            if (formatOutcome.Abort)
            {
                var abortMessage = formatOutcome.AbortMessage ?? "保存已中止；请重新保存。";
                tab.LocalStatusMessage = $"{abortMessage}（草稿保留在缓冲区）";
                host.StatusBarMessage = abortMessage;
                return;
            }

            await documentSaveService.SaveTabAsync(tab);
            var skipReason = formatOutcome.SkipReason;
            tab.LocalStatusMessage = skipReason is null
                ? "已保存到磁盘。"
                : $"已保存到磁盘（已跳过格式化：{skipReason}）。";
            host.StatusBarMessage = skipReason is null
                ? $"已保存：{tab.Title}"
                : $"{tab.Title}：已保存（已跳过格式化：{skipReason}）";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            tab.LocalStatusMessage = $"保存失败：{ex.Message}（缓冲区与草稿已保留）";
            host.StatusBarMessage = $"保存失败：{ex.Message}";
        }
    }

    public async Task ReloadActiveDocumentAsync()
    {
        if (host.ActiveTab is not { IsReadOnly: false } tab) return;
        if (!File.Exists(tab.FilePath))
        {
            host.StatusBarMessage = $"磁盘文件不存在：{tab.FilePath}";
            return;
        }

        try
        {
            var text = await File.ReadAllTextAsync(tab.FilePath, Encoding.UTF8);
            tab.Document.Text = text;
            tab.MarkDiskContent(text);
            tab.LocalStatusMessage = "已重载磁盘版本；按 Ctrl+Z 可恢复刚才的本地草稿。";
            host.StatusBarMessage = $"{tab.Title}：已重载磁盘版本";
            host.RefreshLocalDocumentState(tab);
            host.RefreshFormAfterTextChange(tab);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            host.StatusBarMessage = $"重载失败：{ex.Message}";
        }
    }

    public async Task ForceSaveActiveDocumentAsync()
    {
        if (host.ActiveTab is not { IsReadOnly: false } tab) return;
        try
        {
            await documentSaveService.SaveTabAsync(tab);
            tab.LocalStatusMessage = "已覆盖磁盘文件。";
            host.StatusBarMessage = $"{tab.Title}：已覆盖保存";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
        {
            tab.LocalStatusMessage = $"覆盖保存失败：{ex.Message}（缓冲区与草稿已保留）";
            host.StatusBarMessage = tab.LocalStatusMessage;
        }
    }

    public async Task SaveActiveDocumentAsAsync(string newPath)
    {
        if (host.ActiveTab is null || string.IsNullOrWhiteSpace(newPath)) return;

        var tab = host.ActiveTab;
        var fullPath = Path.GetFullPath(newPath);
        if (string.Equals(fullPath, tab.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            await host.SaveActiveDocumentAsync();
            return;
        }

        if (host.OpenTabs.Any(t => !ReferenceEquals(t, tab)
                                   && string.Equals(t.FilePath, fullPath, StringComparison.OrdinalIgnoreCase)))
        {
            host.StatusBarMessage = $"另存失败：{fullPath} 已在另一个标签中打开。";
            return;
        }

        try
        {
            await AtomicFile.SaveAsync(fullPath, tab.Document.Text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            tab.LocalStatusMessage = $"另存失败：{ex.Message}（缓冲区仍保留在原标签）";
            host.StatusBarMessage = $"另存失败：{ex.Message}";
            return;
        }

        if (tab.IsOld8File && tab.IsLspOpened && lspClient.IsRunning)
        {
            try
            {
                await lspClient.DidCloseAsync(tab.FilePath);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
                System.Diagnostics.Trace.TraceWarning("{0}", caughtException);
            }

            tab.IsLspOpened = false;
        }

        var replacement = new DocumentTabViewModel(
            fullPath,
            tab.Document.Text,
            workspaceRoot: workspaceService.Current.RootDirectory);
        if (replacement.IsFormAvailable)
        {
            replacement.IsFormMode = tab.IsFormMode;
        }

        host.AttachTabBehaviors(replacement);
        var index = host.OpenTabs.IndexOf(tab);
        if (index >= 0)
        {
            host.OpenTabs[index] = replacement;
        }
        else
        {
            host.OpenTabs.Add(replacement);
        }

        host.ActiveTab = replacement;

        if (replacement.IsOld8File)
        {
            await lspDocumentSession.EnsureStartedAsync(workspaceService.Current.RootDirectory);
            if (lspClient.IsRunning)
            {
                await lspClient.DidOpenAsync(
                    replacement.FilePath,
                    replacement.Document.Text,
                    replacement.DocumentVersion);
                replacement.IsLspOpened = true;
            }

            await lspDocumentSession.RefreshActiveDocumentIntelligenceAsync(replacement);
        }

        replacement.LocalStatusMessage = $"已另存为：{fullPath}";
        host.StatusBarMessage = replacement.LocalStatusMessage;
    }

    public async Task CloseTabAsync(DocumentTabViewModel? tab)
    {
        tab ??= host.ActiveTab;
        if (tab is null) return;

        if (tab.IsOld8File && tab.IsLspOpened && lspClient.IsRunning)
        {
            try
            {
                await lspClient.DidCloseAsync(tab.FilePath);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
                System.Diagnostics.Trace.TraceWarning("{0}", caughtException);
            }

            tab.IsLspOpened = false;
        }

        host.InvalidateDocumentDecorations(tab.FilePath);
        var idx = host.OpenTabs.IndexOf(tab);
        host.OpenTabs.Remove(tab);
        if (host.ActiveTab == tab)
        {
            host.ActiveTab = host.OpenTabs.Count > 0
                ? host.OpenTabs[Math.Clamp(idx - 1, 0, host.OpenTabs.Count - 1)]
                : null;
        }

        host.RebuildProblemsList();
        _ = host.RefreshProjectInspectionAfterBufferClosedAsync(tab);
    }
}
