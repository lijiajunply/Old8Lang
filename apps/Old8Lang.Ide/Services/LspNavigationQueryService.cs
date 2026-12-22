using System.Collections.ObjectModel;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>定义/引用/重命名跳转查询所需的宿主状态与回调。</summary>
public interface ILspNavigationQueryHost
{
    DocumentTabViewModel? ActiveTab { get; }
    LspLocation? SymbolDeclaration { get; set; }
    ObservableCollection<ReferenceItemViewModel> References { get; }
    string ReferenceSummaryText { get; set; }
    bool ReferencesIndexIncomplete { get; set; }
    int ReferenceTotalCount { get; set; }
    string WorkspaceIndexStatusText { get; }
    string StatusBarMessage { get; set; }
    bool IsBottomDebugAreaVisible { get; set; }
    int BottomTabIndex { get; set; }
    Func<IReadOnlyList<NavigationLocation>, Task<NavigationLocation?>>? ChooseNavigationLocationAsync { get; }
    Task NavigateToHistoryLocationAsync(NavigationLocation location, bool recordVisit = true);
    IReadOnlyList<NavigationLocation> GetDefinitionLocations(IReadOnlyList<LspLocation> locations);
    Task<bool> ApplyWorkspaceEditSafelyAsync(LspWorkspaceEdit edit);
    void NotifySymbolDeclarationChanged();
    (LspRequestTicket Ticket, CancellationToken Token) BeginLspRequest(
        string feature, string filePath, int documentVersion);
    bool IsLspRequestCurrent(LspRequestTicket ticket, string filePath, int currentDocumentVersion);
    void CompleteLspRequest(LspRequestTicket ticket);
}

/// <summary>
/// LSP 导航查询编排：跳转定义、查找引用、跳转声明/引用位置与符号重命名，
/// 维护引用列表/摘要/声明状态并处理请求版本校验与取消/异常回退。
/// </summary>
public sealed class LspNavigationQueryService(
    LspClient lspClient,
    ILspNavigationQueryHost host)
{
    public async Task GoToDefinitionAsync(int line, int character)
    {
        if (host.ActiveTab is not { IsOld8File: true } tab || !lspClient.IsRunning) return;
        var requestPath = tab.FilePath;
        var requestVersion = tab.DocumentVersion;
        var (ticket, token) = host.BeginLspRequest("definition", requestPath, requestVersion);
        IReadOnlyList<LspLocation> locs;
        try
        {
            locs = await lspClient.RequestDefinitionAsync(requestPath, line, character, token);
            if (!host.IsLspRequestCurrent(ticket, requestPath, requestVersion)) return;
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            return;
        }
        finally
        {
            host.CompleteLspRequest(ticket);
        }

        var candidates = host.GetDefinitionLocations(locs);
        // 定义去重并排除空白路径，保持服务端顺序。
        candidates = [.. candidates
            .Where(item => !string.IsNullOrWhiteSpace(item.FilePath))
            .GroupBy(item => $"{item.FilePath.ToUpperInvariant()}|{item.Line}|{item.Column}")
            .Select(group => group.First())];
        if (candidates.Count == 0)
        {
            host.StatusBarMessage = "未找到符号定义";
            return;
        }

        var chosen = candidates[0];
        if (candidates.Count > 1 && host.ChooseNavigationLocationAsync is not null)
        {
            var selected = await host.ChooseNavigationLocationAsync(candidates);
            if (selected is null)
            {
                host.StatusBarMessage = "已取消选择定义";
                return;
            }

            chosen = selected;
        }

        await host.NavigateToHistoryLocationAsync(chosen);
        if (candidates.Count > 1)
        {
            host.StatusBarMessage = $"找到 {candidates.Count} 处定义，已跳转到 {Path.GetFileName(chosen.FilePath)}:{chosen.Line}";
        }
    }

    public async Task FindReferencesAsync(int line, int character)
    {
        if (host.ActiveTab is not { IsOld8File: true } tab || !lspClient.IsRunning) return;
        var requestPath = tab.FilePath;
        var requestVersion = tab.DocumentVersion;
        host.References.Clear();
        host.ReferenceSummaryText = "";
        host.ReferencesIndexIncomplete = false;
        host.ReferenceTotalCount = 0;
        host.SymbolDeclaration = null;

        IReadOnlyList<LspLocation> references;
        IReadOnlyList<LspLocation> definitions;
        var (ticket, token) = host.BeginLspRequest("references", requestPath, requestVersion);
        var (defTicket, defToken) = host.BeginLspRequest("definition", requestPath, requestVersion);
        try
        {
            definitions = await lspClient.RequestDefinitionAsync(requestPath, line, character, defToken);
            references = await lspClient.RequestReferencesAsync(
                requestPath, line, character, includeDeclaration: false, token);
            if (!host.IsLspRequestCurrent(ticket, requestPath, requestVersion)) return;
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            return;
        }
        finally
        {
            host.CompleteLspRequest(ticket);
            host.CompleteLspRequest(defTicket);
        }

        var declarationLocation = definitions.FirstOrDefault();
        if (declarationLocation is not null)
        {
            host.SymbolDeclaration = declarationLocation;
        }

        static string Key(LspLocation loc) =>
            $"{loc.Uri}|{loc.Range.Start.Line}|{loc.Range.Start.Character}|{loc.Range.End.Line}|{loc.Range.End.Character}";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var declarationKey = declarationLocation is null ? null : Key(declarationLocation);
        foreach (var location in references)
        {
            var key = Key(location);
            if (!seen.Add(key)) continue;
            if (declarationKey is not null && string.Equals(key, declarationKey, StringComparison.Ordinal)) continue;
            var path = LspClient.FromDocumentUri(location.Uri);
            var snippet = ReadReferenceSnippet(path, location.Range.Start.Line);
            host.References.Add(new ReferenceItemViewModel(
                path,
                Path.GetFileName(path),
                location.Range.Start.Line + 1,
                location.Range.Start.Character + 1,
                $"{Path.GetFileName(path)}:{location.Range.Start.Line + 1}:{location.Range.Start.Character + 1}",
                IsDeclaration: false,
                EndLine: location.Range.End.Line + 1,
                EndColumn: location.Range.End.Character + 1,
                ContextSnippet: snippet));
        }

        host.ReferenceTotalCount = host.References.Count;
        host.ReferencesIndexIncomplete = host.WorkspaceIndexStatusText.Contains("未完成", StringComparison.Ordinal) ||
                                         host.WorkspaceIndexStatusText.Contains("预算", StringComparison.Ordinal) ||
                                         host.WorkspaceIndexStatusText.Contains("截断", StringComparison.Ordinal);
        host.ReferenceSummaryText = host.ReferencesIndexIncomplete
            ? $"已找到 {host.References.Count} 处引用，仍有文件未检查"
            : host.References.Count == 0 && declarationLocation is null
                ? "未找到符号定义或引用"
                : $"找到 {host.References.Count} 处引用" + (declarationLocation is null ? "" : "（声明另设跳转入口）");
        host.StatusBarMessage = host.ReferenceSummaryText;
        host.NotifySymbolDeclarationChanged();
        host.IsBottomDebugAreaVisible = true;
        host.BottomTabIndex = 6;
    }

    public async Task JumpToDeclarationAsync()
    {
        if (host.SymbolDeclaration is not { } declaration)
        {
            host.StatusBarMessage = "请先查找引用以确定声明位置";
            return;
        }

        var path = LspClient.FromDocumentUri(declaration.Uri);
        var selection = new NavigationSelection(
            declaration.Range.Start.Line + 1,
            declaration.Range.Start.Character + 1,
            declaration.Range.End.Line + 1,
            declaration.Range.End.Character + 1);
        await host.NavigateToHistoryLocationAsync(new NavigationLocation(
            path,
            declaration.Range.Start.Line + 1,
            declaration.Range.Start.Character + 1,
            selection));
    }

    public async Task OpenReferenceAsync(ReferenceItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Line <= 0) return;
        var selection = item.EndLine > 0
            ? new NavigationSelection(item.Line, item.Column, item.EndLine, Math.Max(1, item.EndColumn))
            : null;
        await host.NavigateToHistoryLocationAsync(new NavigationLocation(item.FilePath, item.Line, Math.Max(1, item.Column), selection));
    }

    public async Task<bool> RenameSymbolAsync(int line, int character, string newName)
    {
        if (host.ActiveTab is not { IsOld8File: true } || !lspClient.IsRunning || string.IsNullOrWhiteSpace(newName)) return false;
        var edit = await lspClient.RequestRenameAsync(host.ActiveTab.FilePath, line, character, newName.Trim());
        if (edit is null)
        {
            host.StatusBarMessage = "当前位置不支持重命名";
            return false;
        }

        var ok = await host.ApplyWorkspaceEditSafelyAsync(edit);
        if (ok) host.StatusBarMessage = $"已重命名为 {newName}（影响 {edit.AffectedFileCount} 个文件）";
        return ok;
    }

    private static string? ReadReferenceSnippet(string filePath, int zeroBasedLine)
    {
        try
        {
            if (!File.Exists(filePath)) return null;
            var lines = File.ReadLines(filePath).Skip(Math.Max(0, zeroBasedLine)).Take(1).ToList();
            if (lines.Count == 0) return null;
            var text = lines[0].Trim();
            return text.Length <= 120 ? text : text[..120] + "…";
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return null;
        }
    }
}
