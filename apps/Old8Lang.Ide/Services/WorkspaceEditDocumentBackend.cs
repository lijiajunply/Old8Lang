using System.Text;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>工作区编辑文档后端所需的宿主状态与界面回调。</summary>
public interface IWorkspaceEditDocumentHost
{
    DocumentTabViewModel? ActiveTab { get; }
    DocumentTabViewModel? FindOpenTabByPath(string path);
    void OnActiveDocumentTextChanged(DocumentTabViewModel tab);
    void RefreshLocalDocumentState(DocumentTabViewModel tab);
}

/// <summary>
/// 工作区编辑文档后端：捕获目标文档快照（打开的标签或磁盘文件）、应用/回滚打开的文档与磁盘内容，
/// 并在应用后刷新外部修改/本地状态。
/// </summary>
public sealed class WorkspaceEditDocumentBackend(IWorkspaceEditDocumentHost host) : IWorkspaceEditBackend
{
    public async Task<WorkspaceEditTargetSnapshot> CaptureAsync(string uri, CancellationToken cancellationToken)
    {
        var path = LspClient.FromDocumentUri(uri);
        var openTab = host.FindOpenTabByPath(path);
        if (openTab is not null)
        {
            return new WorkspaceEditTargetSnapshot(
                uri,
                openTab.FilePath,
                true,
                true,
                openTab.IsReadOnly,
                openTab.IsDirty,
                openTab.Document.Text,
                openTab.DocumentVersion,
                openTab.CheckExternalModification());
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            fullPath = path;
        }

        if (!File.Exists(fullPath))
        {
            return new WorkspaceEditTargetSnapshot(
                uri,
                fullPath,
                false,
                false,
                false,
                false,
                "",
                null,
                false);
        }

        var text = await File.ReadAllTextAsync(fullPath, Encoding.UTF8, cancellationToken);
        bool isReadOnly;
        try
        {
            isReadOnly = new FileInfo(fullPath).IsReadOnly;
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            isReadOnly = true;
        }

        return new WorkspaceEditTargetSnapshot(
            uri,
            fullPath,
            false,
            true,
            isReadOnly,
            false,
            text,
            null,
            false);
    }

    public Task ApplyOpenDocumentAsync(string uri, string updatedText, CancellationToken cancellationToken)
    {
        var tab = host.FindOpenTabByPath(LspClient.FromDocumentUri(uri))
                  ?? throw new InvalidOperationException($"目标文档已不在打开的标签中：{uri}");
        SetOpenTabText(tab, updatedText, restoreDirty: null);
        return Task.CompletedTask;
    }

    public Task WriteDiskAsync(string filePath, string updatedText, CancellationToken cancellationToken)
        => AtomicFile.SaveAsync(filePath, updatedText, cancellationToken);

    public Task RestoreOpenDocumentAsync(
        string uri,
        string originalText,
        bool originalIsDirty,
        CancellationToken cancellationToken)
    {
        var tab = host.FindOpenTabByPath(LspClient.FromDocumentUri(uri))
                  ?? throw new InvalidOperationException($"目标文档已不在打开的标签中：{uri}");
        SetOpenTabText(tab, originalText, originalIsDirty);
        return Task.CompletedTask;
    }

    public Task RestoreDiskAsync(string filePath, string originalText, CancellationToken cancellationToken)
        => AtomicFile.SaveAsync(filePath, originalText, cancellationToken);

    public Task RefreshAsync(string uri, CancellationToken cancellationToken)
    {
        var tab = host.FindOpenTabByPath(LspClient.FromDocumentUri(uri));
        if (tab is not null)
        {
            tab.CheckExternalModification();
            if (tab.HasExternalConflict)
            {
                tab.LocalStatusMessage = "检测到外部修改冲突，已中止编辑并刷新状态；草稿保留在缓冲区。";
            }

            if (ReferenceEquals(tab, host.ActiveTab))
            {
                host.RefreshLocalDocumentState(tab);
            }
        }

        return Task.CompletedTask;
    }

    private void SetOpenTabText(DocumentTabViewModel tab, string text, bool? restoreDirty)
    {
        var versionBefore = tab.DocumentVersion;
        tab.Document.Text = text;
        if (tab.DocumentVersion == versionBefore)
        {
            // 无界面宿主/非活动标签不会触发编辑器 TextChanged，需要手动同步版本与 LSP。
            host.OnActiveDocumentTextChanged(tab);
        }
        else
        {
            tab.IsDirty = true;
        }

        if (restoreDirty is { } dirty)
        {
            tab.IsDirty = dirty;
        }

        host.RefreshLocalDocumentState(tab);
    }
}
