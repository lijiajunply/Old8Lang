using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>工作区文件/目录增删改名编排所需的宿主状态与回调。</summary>
public interface IWorkspaceFileOperationsHost
{
    IReadOnlyList<DocumentTabViewModel> OpenTabs { get; }
    DocumentTabViewModel? ActiveTab { get; set; }
    IReadOnlyList<BreakpointItemViewModel> Breakpoints { get; }
    Task OpenFileAsync(string filePath);
    Task CloseTabAsync(DocumentTabViewModel? tab);
    string GetRelativePath(string fullPath);
    string StatusBarMessage { get; set; }
    void NotifyEditorDecorationsChanged();
}

/// <summary>
/// 工作区文件树节点编排：创建文件/目录、重命名/删除节点，并同步标签页、断点与 DAP 会话路径。
/// </summary>
public sealed class WorkspaceFileOperationsService(
    WorkspaceService workspaceService,
    WorkspaceExplorerViewModel workspaceExplorer,
    DapClient dapClient,
    DebugSessionSyncService debugSessionSync,
    IWorkspaceFileOperationsHost host)
{
    public async Task<string> CreateFileInWorkspaceAsync(
        string parentDirectory,
        string fileName,
        bool autoAppendOld8Extension = false,
        string? initialContent = null)
    {
        var normalizedName = fileName.Trim();
        if (autoAppendOld8Extension &&
            !string.IsNullOrWhiteSpace(normalizedName) &&
            !Path.HasExtension(normalizedName))
        {
            normalizedName += ".old8";
        }

        var createdPath = workspaceService.CreateFile(parentDirectory, normalizedName, initialContent);
        RefreshFileTree();
        await host.OpenFileAsync(createdPath);
        host.StatusBarMessage = $"已创建文件：{host.GetRelativePath(createdPath)}";
        return createdPath;
    }

    public string CreateDirectoryInWorkspace(string parentDirectory, string directoryName)
    {
        var createdPath = workspaceService.CreateDirectory(parentDirectory, directoryName);
        RefreshFileTree();
        host.StatusBarMessage = $"已创建目录：{host.GetRelativePath(createdPath)}";
        return createdPath;
    }

    public async Task<string> RenameWorkspaceNodeAsync(string fullPath, string newName)
    {
        var normalizedOld = Path.GetFullPath(fullPath);
        var wasDirectory = Directory.Exists(normalizedOld);
        var affectedTabs = host.OpenTabs
            .Where(t => IsSameOrChildPath(t.FilePath, normalizedOld, wasDirectory))
            .ToArray();
        var wasActiveTab = host.ActiveTab is not null && affectedTabs.Contains(host.ActiveTab);
        var affectedBreakpoints = host.Breakpoints
            .Where(b => IsSameOrChildPath(b.FilePath, normalizedOld, wasDirectory))
            .ToArray();
        var previousBreakpointPaths = affectedBreakpoints
            .Select(b => b.FilePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var newPath = workspaceService.RenamePath(normalizedOld, newName);
        RefreshFileTree();
        foreach (var breakpoint in affectedBreakpoints)
        {
            breakpoint.FilePath = RemapRenamedPath(breakpoint.FilePath, normalizedOld, newPath);
            breakpoint.State = BreakpointState.Pending;
            breakpoint.ActualLine = null;
            breakpoint.StatusMessage = null;
        }

        if (affectedBreakpoints.Length > 0)
        {
            if (dapClient.IsConnected)
            {
                foreach (var previousPath in previousBreakpointPaths)
                {
                    await debugSessionSync.SyncFileBreakpointsToDapAsync(previousPath);
                }

                await debugSessionSync.SyncAllBreakpointsToDapAsync();
            }

            host.NotifyEditorDecorationsChanged();
        }

        var newActivePath = wasActiveTab && host.ActiveTab is not null
            ? RemapRenamedPath(host.ActiveTab.FilePath, normalizedOld, newPath)
            : null;

        foreach (var tab in affectedTabs)
        {
            var remapped = RemapRenamedPath(tab.FilePath, normalizedOld, newPath);
            await host.CloseTabAsync(tab);
            if (File.Exists(remapped))
            {
                await host.OpenFileAsync(remapped);
            }
        }

        if (newActivePath is not null)
        {
            var reopenedActive = host.OpenTabs.FirstOrDefault(t =>
                string.Equals(Path.GetFullPath(t.FilePath), Path.GetFullPath(newActivePath), StringComparison.OrdinalIgnoreCase));
            if (reopenedActive is not null)
            {
                host.ActiveTab = reopenedActive;
            }
        }

        host.StatusBarMessage = $"已重命名为：{host.GetRelativePath(newPath)}";
        return newPath;
    }

    public async Task DeleteWorkspaceNodeAsync(string fullPath)
    {
        var normalized = Path.GetFullPath(fullPath);
        var isDirectory = Directory.Exists(normalized);
        var affectedTabs = host.OpenTabs
            .Where(t => IsSameOrChildPath(t.FilePath, normalized, isDirectory))
            .ToArray();

        foreach (var tab in affectedTabs)
        {
            await host.CloseTabAsync(tab);
        }

        var display = host.GetRelativePath(normalized);
        workspaceService.DeletePath(normalized);
        RefreshFileTree();
        host.StatusBarMessage = $"已删除：{display}";
    }

    private void RefreshFileTree() => workspaceExplorer.ReplaceFileTree(workspaceService.BuildFileTree());

    private static bool IsSameOrChildPath(string candidatePath, string targetPath, bool targetIsDirectory)
    {
        var normCandidate = Path.GetFullPath(candidatePath);
        var normTarget = Path.GetFullPath(targetPath);
        if (string.Equals(normCandidate, normTarget, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!targetIsDirectory) return false;
        var prefix = normTarget.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return normCandidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string RemapRenamedPath(string originalFilePath, string oldRootPath, string newRootPath)
    {
        var normFile = Path.GetFullPath(originalFilePath);
        var normOld = Path.GetFullPath(oldRootPath);
        if (string.Equals(normFile, normOld, StringComparison.OrdinalIgnoreCase))
        {
            return newRootPath;
        }

        var relative = Path.GetRelativePath(normOld, normFile);
        return Path.GetFullPath(Path.Combine(newRootPath, relative));
    }
}
