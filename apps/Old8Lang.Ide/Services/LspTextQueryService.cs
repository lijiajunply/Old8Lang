using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>文本查询类语言服务请求所需的宿主状态与回调。</summary>
public interface ILspTextQueryHost
{
    DocumentTabViewModel? ActiveTab { get; }
    bool IsLspRequestAvailable { get; }
    string HoverInfoText { get; set; }
    string SignatureHelpText { get; set; }
    string SignatureHelpPrefix { get; set; }
    string SignatureHelpActiveParameter { get; set; }
    string SignatureHelpSuffix { get; set; }
    string SignatureHelpParameterLabel { get; set; }
    string StatusBarMessage { get; set; }
    (LspRequestTicket Ticket, CancellationToken Token) BeginLspRequest(
        string feature, string filePath, int documentVersion);
    bool IsLspRequestCurrent(LspRequestTicket ticket, string filePath, int currentDocumentVersion);
    void CompleteLspRequest(LspRequestTicket ticket);
}

/// <summary>
/// LSP 文本查询编排：补全、悬停、签名帮助与代码操作请求，统一处理未就绪/取消/异常回退与结果展示。
/// </summary>
public sealed class LspTextQueryService(
    LspClient lspClient,
    ILspFeatureGateway lspFeatureGateway,
    ILspTextQueryHost host)
{
    public async Task<CompletionRequestOutcome> RequestCompletionOutcomeAsync(
        int line,
        int character,
        int triggerKind = 1,
        string? triggerCharacter = null,
        CancellationToken ct = default)
    {
        if (host.ActiveTab is null || !host.ActiveTab.IsOld8File || !lspClient.IsRunning)
        {
            return CompletionRequestOutcome.NotReady;
        }

        try
        {
            var list = await lspClient.RequestCompletionListAsync(
                host.ActiveTab.FilePath, line, character, triggerKind, triggerCharacter, ct);
            return CompletionRequestOutcome.Success(list);
        }
        catch (OperationCanceledException)
        {
            return CompletionRequestOutcome.Canceled;
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            return CompletionRequestOutcome.Failed;
        }
    }

    public async Task<LspHoverResult?> RequestHoverAsync(int line, int character, CancellationToken ct = default)
    {
        if (host.ActiveTab is null || !host.ActiveTab.IsOld8File || !lspClient.IsRunning) return null;
        try
        {
            return await lspClient.RequestHoverAsync(host.ActiveTab.FilePath, line, character, ct);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            return null;
        }
    }

    public async Task<string?> RequestHoverTextAsync(int line, int character, CancellationToken ct = default)
    {
        var hover = await RequestHoverAsync(line, character, ct);
        return hover?.MarkdownContent;
    }

    public async Task UpdateHoverAsync(int line, int character)
    {
        if (host.ActiveTab is not { IsOld8File: true } || !lspClient.IsRunning) return;
        try
        {
            var hover = await lspClient.RequestHoverAsync(host.ActiveTab.FilePath, line, character);
            host.HoverInfoText = hover?.MarkdownContent ?? "";
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
    }

    public async Task<LspSignatureHelpResult?> RequestSignatureHelpAsync(
        int line,
        int character,
        CancellationToken cancellationToken = default)
    {
        if (host.ActiveTab is not { IsOld8File: true } tab || !lspClient.IsRunning)
        {
            return null;
        }

        var requestPath = tab.FilePath;
        var requestVersion = tab.DocumentVersion;
        var (ticket, requestToken) = host.BeginLspRequest("signatureHelp", requestPath, requestVersion);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, requestToken);
        try
        {
            var result = await lspClient.RequestSignatureHelpAsync(
                requestPath,
                line,
                character,
                linked.Token);
            return host.IsLspRequestCurrent(ticket, requestPath, requestVersion) ? result : null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            return null;
        }
        finally
        {
            host.CompleteLspRequest(ticket);
        }
    }

    public void ApplySignatureHelp(LspSignatureHelpResult? result)
    {
        var presentation = SignatureHelpFormatter.Present(result);
        host.SignatureHelpText = presentation.AccessibleText;
        host.SignatureHelpPrefix = presentation.Prefix;
        host.SignatureHelpActiveParameter = presentation.ActiveParameter;
        host.SignatureHelpSuffix = presentation.Suffix;
        host.SignatureHelpParameterLabel = presentation.ParameterLabel;
    }

    public Task<IReadOnlyList<LspCodeAction>> RequestCodeActionsAsync(
        LspRange range,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? only = null)
    {
        return RequestCodeActionsCoreAsync(range, cancellationToken, only);
    }

    private async Task<IReadOnlyList<LspCodeAction>> RequestCodeActionsCoreAsync(
        LspRange range,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? only)
    {
        var tab = host.ActiveTab;
        if (tab is not { IsOld8File: true } || !host.IsLspRequestAvailable)
        {
            return [];
        }

        var diagnostics = tab.Diagnostics
            .Where(diagnostic => Overlaps(diagnostic.Range, range))
            .ToList();
        try
        {
            return await lspFeatureGateway.RequestCodeActionsAsync(
                tab.FilePath,
                range,
                diagnostics,
                cancellationToken,
                only);
        }
        catch (OperationCanceledException)
        {
            return [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            host.StatusBarMessage = $"获取代码操作失败：{ex.Message}";
            return [];
        }
    }

    private static bool Overlaps(LspRange diagnostic, LspRange range)
    {
        static bool Before(LspPosition left, LspPosition right) =>
            left.Line < right.Line || (left.Line == right.Line && left.Character < right.Character);
        static bool IsSinglePoint(LspRange candidate) =>
            candidate.Start.Line == candidate.End.Line && candidate.Start.Character == candidate.End.Character;

        if (IsSinglePoint(range))
        {
            return !Before(range.Start, diagnostic.Start) && !Before(diagnostic.End, range.Start);
        }

        return !Before(diagnostic.End, range.Start) && !Before(range.End, diagnostic.Start);
    }
}
