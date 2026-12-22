using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>
/// 文档保存编排：保存前校验项目配置/未命名标签/外部修改，按目标确认并批量保存脏文档，
/// 处理 LSP didSave、表单遮罩与保存后的工作区刷新。
/// </summary>
public sealed class DocumentSaveService(
    LspClient lspClient,
    Func<IReadOnlyList<DocumentTabViewModel>> openTabsProvider,
    Func<WorkspaceState> activeContextProvider,
    Func<IReadOnlyList<string>, Task<bool>?> confirmSaveDirtyFiles,
    Func<Task> refreshWorkspaceIndexStatusAsync,
    Action refreshWorkspaceFromSavedConfig,
    Action refreshTests,
    Action<string> setStatusBar)
{
    public async Task<bool> SaveDirtyDocumentsBeforeActionAsync(string? targetPath = null)
    {
        var dirtyTabs = openTabsProvider().Where(t => t.IsDirty && !t.IsReadOnly).ToList();
        if (dirtyTabs.Count == 0) return true;

        // 先整体校验项目配置，避免前几个文件已保存、最后卡在无效 JSON 上。
        foreach (var configTab in dirtyTabs.Where(t => t.IsProjectConfig))
        {
            if (!ProjectConfigValidator.TryValidate(configTab.Document.Text, out var configError))
            {
                configTab.LocalStatusMessage = $"项目配置无法保存：{configError}";
                setStatusBar($"{configTab.Title} 配置无效，已中止当前操作。");
                return false;
            }
        }

        // 未命名脏标签无法直接保存到磁盘：先友好中止，避免后续路径规范化抛异常。
        var untitledTab = dirtyTabs.FirstOrDefault(t => string.IsNullOrWhiteSpace(t.FilePath));
        if (untitledTab is not null)
        {
            untitledTab.LocalStatusMessage = "未命名文档需先另存为磁盘文件后再运行。";
            setStatusBar($"{untitledTab.Title} 尚未保存到磁盘，已中止当前操作。");
            return false;
        }

        var activeContext = activeContextProvider();
        var targetFullPath = string.IsNullOrWhiteSpace(targetPath) ? null : Path.GetFullPath(targetPath);
        var relatedTabs = new HashSet<DocumentTabViewModel>();
        if (targetFullPath is not null)
        {
            foreach (var tab in dirtyTabs)
            {
                if (string.Equals(Path.GetFullPath(tab.FilePath), targetFullPath, StringComparison.OrdinalIgnoreCase) ||
                    (tab.IsProjectConfig && !string.IsNullOrWhiteSpace(activeContext.ConfigFilePath) &&
                     string.Equals(Path.GetFullPath(tab.FilePath), Path.GetFullPath(activeContext.ConfigFilePath), StringComparison.OrdinalIgnoreCase)))
                {
                    relatedTabs.Add(tab);
                }
            }

            var unrelated = dirtyTabs.Where(t => !relatedTabs.Contains(t)).ToList();
            if (unrelated.Count > 0)
            {
                var labels = unrelated
                    .Select(t =>
                    {
                        var basePath = activeContext.RootDirectory ?? Path.GetDirectoryName(t.FilePath);
                        var displayPath = string.IsNullOrWhiteSpace(basePath)
                            ? t.FilePath
                            : Path.GetRelativePath(basePath, t.FilePath);
                        return $"{t.Title}（{displayPath}）";
                    })
                    .ToList();
                var confirmation = confirmSaveDirtyFiles(labels);
                if (confirmation is not null && !await confirmation)
                {
                    setStatusBar("已取消启动：未确认保存关联的未保存修改。");
                    return false;
                }
            }
        }

        var snapshots = dirtyTabs.ToDictionary(
            t => t,
            t => (Version: t.DocumentVersion, t.Document.Text));

        foreach (var tab in dirtyTabs)
        {
            if (tab.CheckExternalModification())
            {
                tab.LocalStatusMessage = "磁盘文件已被外部修改，已暂停批量保存；请重载或覆盖保存后重试。";
                setStatusBar($"{tab.Title} 存在外部修改冲突，已中止当前操作。");
                return false;
            }

            if (string.IsNullOrWhiteSpace(tab.FilePath))
            {
                tab.LocalStatusMessage = "未命名文档需先另存为磁盘文件后再运行。";
                setStatusBar($"{tab.Title} 尚未保存到磁盘，已中止当前操作。");
                return false;
            }

            try
            {
                await SaveTabAsync(tab);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
            {
                tab.LocalStatusMessage = $"保存失败：{ex.Message}（草稿保留在缓冲区）";
                setStatusBar($"{tab.Title} 保存失败，已中止当前操作。");
                return false;
            }

            var snapshot = snapshots[tab];
            if (tab.DocumentVersion != snapshot.Version ||
                !string.Equals(tab.Document.Text, snapshot.Text, StringComparison.Ordinal))
            {
                setStatusBar($"{tab.Title} 在保存期间再次变化，已中止本次启动。");
                return false;
            }
        }

        return true;
    }

    public async Task SaveTabAsync(DocumentTabViewModel tab)
    {
        if (tab.IsProjectConfig &&
            !ProjectConfigValidator.TryValidate(tab.Document.Text, out var configError))
        {
            throw new InvalidOperationException(configError);
        }

        tab.SaveToDisk();
        if (tab.IsOld8File && tab.IsLspOpened && lspClient.IsRunning)
        {
            await lspClient.DidSaveAsync(tab.FilePath, tab.Document.Text);
            await refreshWorkspaceIndexStatusAsync();
        }

        tab.EnvForm?.MaskAllRevealed();
        tab.ProjectForm?.MaskAllRevealed();

        if (tab.IsProjectConfig)
        {
            refreshWorkspaceFromSavedConfig();
            if (lspClient.IsRunning)
            {
                refreshTests();
            }
        }
    }

    public void MaskSensitiveForms()
    {
        foreach (var tab in openTabsProvider())
        {
            tab.EnvForm?.MaskAllRevealed();
            tab.ProjectForm?.MaskAllRevealed();
        }
    }
}
