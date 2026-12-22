using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>LSP 文档装饰与请求生命周期编排所需的宿主状态和回调。</summary>
public interface ILspDocumentDecorationsHost
{
    DocumentTabViewModel? ActiveTab { get; }
    IdeSettings CurrentSettings { get; }
    DocumentTabViewModel? FindOpenTabByPath(string path);
    void NotifyEditorDecorationsChanged();
    void NotifyLspCapabilitiesChanged();
}

/// <summary>
/// LSP 文档装饰与请求生命周期编排：能力快照维护、请求票据协调、文档装饰缓存失效与
/// 按可见范围聚合 inlay/高亮/选择/折叠/链接/语义令牌并在过期/关闭/重启时丢弃结果。
/// </summary>
public sealed class LspDocumentDecorationsService(
    LspClient lspClient,
    ILspDocumentDecorationsHost host)
{
    private readonly LspRequestCoordinator _lspRequests = new();
    private readonly Dictionary<string, DocumentDecorationSnapshot> _decorationsByFile = new(StringComparer.OrdinalIgnoreCase);
    private LspCapabilitySnapshot _lspCapabilities = LspCapabilitySnapshot.None;

    public LspCapabilitySnapshot Capabilities => _lspCapabilities;

    public void OnLspStarted()
    {
        _lspRequests.OnServiceRestarted();
        _lspCapabilities = LspCapabilitySnapshot.FromClient(lspClient);
        ClearAllDocumentDecorations();
        host.NotifyLspCapabilitiesChanged();
    }

    public void OnLspStopped()
    {
        _lspRequests.OnServiceRestarted();
        _lspCapabilities = LspCapabilitySnapshot.None;
        ClearAllDocumentDecorations();
        host.NotifyLspCapabilitiesChanged();
    }

    public (LspRequestTicket Ticket, CancellationToken Token) BeginLspRequest(
        string feature,
        string filePath,
        int documentVersion) =>
        _lspRequests.Begin(feature, LspClient.ToDocumentUri(filePath), documentVersion);

    public bool IsLspRequestCurrent(LspRequestTicket ticket, string filePath, int currentDocumentVersion)
    {
        if (!_lspRequests.IsValidForVersion(ticket, currentDocumentVersion)) return false;
        if (!string.Equals(ticket.DocumentUri, LspClient.ToDocumentUri(filePath), StringComparison.Ordinal)) return false;
        var tab = host.FindOpenTabByPath(filePath);
        return tab is not null && tab.DocumentVersion == currentDocumentVersion;
    }

    public void CompleteLspRequest(LspRequestTicket ticket) => _lspRequests.Complete(ticket);

    public DocumentDecorationSnapshot? GetDecorationsForFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        return _decorationsByFile.TryGetValue(filePath, out var snapshot) ? snapshot : null;
    }

    public void InvalidateDocumentChange(string filePath)
    {
        _lspRequests.InvalidateDocument(LspClient.ToDocumentUri(filePath));
        _decorationsByFile.Remove(filePath);
    }

    public void InvalidateDocumentDecorations(string filePath)
    {
        _lspRequests.InvalidateDocument(LspClient.ToDocumentUri(filePath));
        if (_decorationsByFile.Remove(filePath))
        {
            host.NotifyEditorDecorationsChanged();
        }
    }

    private void ClearAllDocumentDecorations()
    {
        _decorationsByFile.Clear();
        host.NotifyEditorDecorationsChanged();
    }

    public async Task RefreshDocumentDecorationsAsync(
        DocumentTabViewModel? tab = null,
        VisibleRange? visibleRange = null,
        CancellationToken cancellationToken = default)
    {
        tab ??= host.ActiveTab;
        if (tab is not { IsOld8File: true, IsReadOnly: false })
        {
            return;
        }

        var path = tab.FilePath;
        var version = tab.DocumentVersion;
        var editor = host.CurrentSettings.Editor;
        var caps = _lspCapabilities;

        if (!lspClient.IsRunning || caps == LspCapabilitySnapshot.None)
        {
            if (_decorationsByFile.Remove(path)) host.NotifyEditorDecorationsChanged();
            return;
        }

        var lines = Math.Max(1, tab.Document.LineCount);
        var view = visibleRange is { IsValid: true }
            ? visibleRange
            : new VisibleRange(0, Math.Min(lines - 1, Math.Max(0, tab.CaretLine + 80)));
        var startLine = Math.Clamp(view.StartLine, 0, lines - 1);
        var endLine = Math.Clamp(view.EndLine, startLine, lines - 1);
        var caretLine = Math.Clamp(tab.CaretLine - 1, 0, lines - 1);
        var caretChar = Math.Max(0, tab.CaretColumn - 1);
        var wantParamHints = editor.ParameterHints;
        var wantInferredHints = editor.InferredTypeHints;
        var wantInlay = caps.InlayHints && (wantParamHints || wantInferredHints);

        async Task<(bool Ok, T? Value)> RunAsync<T>(
            string feature,
            Func<LspRequestTicket, CancellationToken, Task<T>> request) where T : class
        {
            if (!lspClient.IsRunning) return (false, null);
            var (ticket, token) = BeginLspRequest(feature, path, version);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cancellationToken);
            try
            {
                var value = await request(ticket, linked.Token);
                if (!IsLspRequestCurrent(ticket, path, version))
                {
                    return (false, null);
                }

                return (true, value);
            }
            catch (OperationCanceledException)
            {
                return (false, null);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
            {
                return (false, null);
            }
            finally
            {
                CompleteLspRequest(ticket);
            }
        }

        IReadOnlyList<LspInlayHint> inlayHints = [];
        IReadOnlyList<LspDocumentHighlight> highlights = [];
        IReadOnlyList<LspRange> selectionRanges = [];
        IReadOnlyList<LspFoldingRange> foldingRanges = [];
        IReadOnlyList<LspDocumentLink> links = [];
        IReadOnlyList<LspSemanticToken> semanticTokens = [];

        var tasks = new List<Task>();

        if (wantInlay)
        {
            var endLineLength = tab.Document.GetLineByNumber(endLine + 1).Length;
            var range = new LspRange(
                new LspPosition(startLine, 0),
                new LspPosition(endLine, Math.Max(0, endLineLength)));
            tasks.Add(RunAsync("inlayHint", (_, ct) => lspClient.RequestInlayHintsAsync(path, range, ct))
                .ContinueWith(t =>
                {
                    if (!t.Result.Ok || t.Result.Value is null) return;
                    inlayHints = [.. t.Result.Value
                        .Where(hint => (hint.Kind == 1 && wantParamHints) ||
                                       (hint.Kind != 1 && wantInferredHints))];
                }, TaskScheduler.Default));
        }

        if (editor.DocumentHighlights && caps.DocumentHighlights)
        {
            tasks.Add(RunAsync("documentHighlight", (_, ct) =>
                    lspClient.RequestDocumentHighlightsAsync(path, caretLine, caretChar, ct))
                .ContinueWith(t =>
                {
                    if (t.Result.Ok && t.Result.Value is not null) highlights = t.Result.Value;
                }, TaskScheduler.Default));
        }

        if (caps.SelectionRanges)
        {
            tasks.Add(RunAsync("selectionRange", (_, ct) =>
                    lspClient.RequestSelectionRangesAsync(path, caretLine, caretChar, ct))
                .ContinueWith(t =>
                {
                    if (t.Result.Ok && t.Result.Value is not null) selectionRanges = t.Result.Value;
                }, TaskScheduler.Default));
        }

        if (editor.Folding && caps.FoldingRanges)
        {
            tasks.Add(RunAsync("foldingRange", (_, ct) => lspClient.RequestFoldingRangesAsync(path, ct))
                .ContinueWith(t =>
                {
                    if (t.Result.Ok && t.Result.Value is not null) foldingRanges = t.Result.Value;
                }, TaskScheduler.Default));
        }

        if (editor.DocumentLinks && caps.DocumentLinks)
        {
            tasks.Add(RunAsync("documentLink", (_, ct) => lspClient.RequestDocumentLinksAsync(path, ct))
                .ContinueWith(t =>
                {
                    if (t.Result.Ok && t.Result.Value is not null) links = t.Result.Value;
                }, TaskScheduler.Default));
        }

        if (editor.SemanticTokens && caps.SemanticTokens)
        {
            tasks.Add(RunAsync("semanticTokens", (_, ct) => lspClient.RequestSemanticTokensAsync(path, ct))
                .ContinueWith(t =>
                {
                    if (t.Result.Ok && t.Result.Value is not null) semanticTokens = t.Result.Value;
                }, TaskScheduler.Default));
        }

        await Task.WhenAll(tasks).ConfigureAwait(true);

        // 任一请求期间文档被编辑/关闭/服务重启，则整组结果丢弃。
        if (!lspClient.IsRunning ||
            !ReferenceEquals(host.FindOpenTabByPath(path), tab) ||
            tab.DocumentVersion != version ||
            cancellationToken.IsCancellationRequested)
        {
            return;
        }

        _decorationsByFile[path] = new DocumentDecorationSnapshot(
            path,
            version,
            inlayHints,
            highlights,
            selectionRanges,
            foldingRanges,
            links,
            semanticTokens,
            new VisibleRange(startLine, endLine));
        host.NotifyEditorDecorationsChanged();
    }

    public LspRange? GetParentSelectionRange(int fromLine, int fromCharacter, int toLine, int toCharacter, string direction)
    {
        var snapshot = GetDecorationsForFile(host.ActiveTab?.FilePath);
        if (snapshot is null || snapshot.SelectionRanges.Count == 0) return null;
        static int StartKey(LspRange r) => r.Start.Line * 100000 + r.Start.Character;
        static int EndKey(LspRange r) => r.End.Line * 100000 + r.End.Character;
        var currentStart = fromLine * 100000 + fromCharacter;
        var currentEnd = toLine * 100000 + toCharacter;

        if (direction == "expand")
        {
            foreach (var range in snapshot.SelectionRanges)
            {
                var s = StartKey(range);
                var e = EndKey(range);
                if (s <= currentStart && e >= currentEnd && (s < currentStart || e > currentEnd))
                {
                    return range;
                }
            }

            return snapshot.SelectionRanges.LastOrDefault();
        }

        for (var i = snapshot.SelectionRanges.Count - 1; i >= 0; i--)
        {
            var range = snapshot.SelectionRanges[i];
            var s = StartKey(range);
            var e = EndKey(range);
            if (s >= currentStart && e <= currentEnd && (s > currentStart || e < currentEnd))
            {
                return range;
            }
        }

        return snapshot.SelectionRanges.FirstOrDefault();
    }
}
