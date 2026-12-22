using System.Collections.ObjectModel;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>统一搜索入口解析所需的宿主状态与回调。</summary>
public interface IUnifiedSearchHost
{
    DocumentTabViewModel? ActiveTab { get; }
    ObservableCollection<LspDocumentSymbol> DocumentOutline { get; }
    Task OpenFileAsync(string filePath);
    Task JumpToSourceAsync(string filePath, int line, int column);
    Task<bool> ExecuteCommandAsync(string commandId);
    void NavigateToLocation(string filePath, int line, int column);
    void FocusEditor();
}

/// <summary>
/// 统一搜索编排：聚合当前文档大纲符号与 LSP 工作区符号，并解析执行文件/符号/命令类搜索结果。
/// </summary>
public sealed class UnifiedSearchService(
    WorkspaceService workspaceService,
    LspClient lspClient,
    IUnifiedSearchHost host)
{
    public async Task<IReadOnlyList<SearchSymbolCandidate>> SearchSymbolsAsync(string query, CancellationToken ct)
    {
        var results = new List<SearchSymbolCandidate>();
        var root = workspaceService.Current.RootDirectory;

        // 1. 当前文档大纲符号（即使离线/跨工作区也能即时定位）
        if (host.ActiveTab is { } activeTab && host.DocumentOutline.Count > 0)
        {
            var rel = !string.IsNullOrWhiteSpace(root) &&
                      activeTab.FilePath.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? Path.GetRelativePath(root, activeTab.FilePath).Replace('\\', '/')
                : activeTab.Title;
            FlattenOutlineSymbols(host.DocumentOutline, activeTab.FilePath, rel, container: null, results);
        }

        // 2. LSP 工作区符号
        if (lspClient.IsRunning)
        {
            var lspSymbols = await lspClient.RequestWorkspaceSymbolsAsync(query, ct);
            foreach (var sym in lspSymbols)
            {
                var path = LspClient.FromDocumentUri(sym.Location.Uri);
                var rel = !string.IsNullOrWhiteSpace(root) &&
                          path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                    ? Path.GetRelativePath(root, path).Replace('\\', '/')
                    : Path.GetFileName(path);
                results.Add(new SearchSymbolCandidate(
                    sym.Name,
                    sym.ContainerName,
                    path,
                    rel,
                    sym.Location.Range.Start.Line + 1,
                    sym.Location.Range.Start.Character + 1,
                    sym.Kind));
            }
        }

        return results;
    }

    public async Task<bool> ExecuteItemAsync(UnifiedSearchItem item)
    {
        switch (item.Kind)
        {
            case UnifiedSearchItemKind.File or UnifiedSearchItemKind.RecentFile when !string.IsNullOrWhiteSpace(item.FilePath):
                await host.OpenFileAsync(item.FilePath);
                if (item.Line > 0)
                {
                    host.NavigateToLocation(item.FilePath, item.Line, Math.Max(1, item.Column));
                }
                else
                {
                    host.FocusEditor();
                }

                return true;

            case UnifiedSearchItemKind.Symbol when !string.IsNullOrWhiteSpace(item.FilePath):
                await host.JumpToSourceAsync(item.FilePath, Math.Max(1, item.Line), Math.Max(1, item.Column));
                return true;

            case UnifiedSearchItemKind.Command or UnifiedSearchItemKind.RecentCommand when !string.IsNullOrWhiteSpace(item.CommandId):
                return await host.ExecuteCommandAsync(item.CommandId);

            default:
                return false;
        }
    }

    private static void FlattenOutlineSymbols(
        IEnumerable<LspDocumentSymbol> symbols,
        string filePath,
        string relativePath,
        string? container,
        List<SearchSymbolCandidate> output)
    {
        foreach (var sym in symbols)
        {
            output.Add(new SearchSymbolCandidate(
                sym.Name,
                container,
                filePath,
                relativePath,
                sym.SelectionRange.Start.Line + 1,
                sym.SelectionRange.Start.Character + 1,
                sym.Kind));
            if (sym.Children is { Count: > 0 })
            {
                FlattenOutlineSymbols(sym.Children, filePath, relativePath, sym.Name, output);
            }
        }
    }
}
