using System.Collections.ObjectModel;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Workspace;

namespace Old8Lang.Ide.ViewModels;

/// <summary>文档标签页与文档级导航数据：标签页、大纲、搜索结果与工作区符号。</summary>
public sealed class DocumentTabsViewModel
{
    public ObservableCollection<DocumentTabViewModel> OpenTabs { get; } = [];
    public ObservableCollection<LspDocumentSymbol> DocumentOutline { get; } = [];
    public ObservableCollection<TextSearchMatch> SearchMatches { get; } = [];
    public ObservableCollection<LspWorkspaceSymbol> WorkspaceSymbols { get; } = [];

    public DocumentTabViewModel? FindByPath(string path)
    {
        var fullPath = path;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 非法路径按原文比较，交由后端返回目标不存在。
        }

        return OpenTabs.FirstOrDefault(tab =>
            string.Equals(tab.FilePath, fullPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(tab.FilePath, path, StringComparison.OrdinalIgnoreCase));
    }
}
