using AvaloniaEdit.Document;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>
/// 文档格式化协调：捕获格式化目标快照、校验目标仍是最新状态，并通过语言服务网关请求并应用文本编辑。
/// </summary>
public sealed class DocumentFormattingService(
    ILspFeatureGateway lspFeatureGateway,
    Func<TimeSpan> timeoutProvider)
{
    public sealed record FormatTarget(
        DocumentTabViewModel Tab,
        string FilePath,
        TextDocument Document,
        int Version,
        string Text,
        int TabSize,
        bool InsertSpaces);

    public sealed record FormatRequestResult(
        bool Failed,
        bool HasEdits,
        string? UpdatedText,
        string? Error);

    public FormatTarget CaptureTarget(DocumentTabViewModel tab, int tabSize, bool insertSpaces) =>
        new(tab, tab.FilePath, tab.Document, tab.DocumentVersion, tab.Document.Text, tabSize, insertSpaces);

    public bool IsTargetCurrent(
        FormatTarget target,
        IReadOnlyCollection<DocumentTabViewModel> openTabs,
        DocumentTabViewModel? activeTab,
        bool requireActive)
    {
        if (!openTabs.Contains(target.Tab)) return false;
        if (!ReferenceEquals(target.Tab.Document, target.Document)) return false;
        if (target.Tab.DocumentVersion != target.Version) return false;
        if (!string.Equals(target.Document.Text, target.Text, StringComparison.Ordinal)) return false;
        if (target.Tab.IsReadOnly) return false;
        if (requireActive && !ReferenceEquals(activeTab, target.Tab)) return false;
        return true;
    }

    public async Task<FormatRequestResult> RequestFormatEditsAsync(FormatTarget target, CancellationToken ct)
    {
        using var timeoutCts = new CancellationTokenSource(timeoutProvider());
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        try
        {
            var edits = await lspFeatureGateway.RequestFormattingAsync(
                target.FilePath,
                target.TabSize,
                target.InsertSpaces,
                linkedCts.Token);

            if (edits.Count == 0)
            {
                return new FormatRequestResult(false, false, target.Text, null);
            }

            if (!TextEditApplier.TryApplyEdits(target.Text, edits, out var updated, out var error))
            {
                return new FormatRequestResult(true, false, null, error ?? "格式化编辑无效。");
            }

            return new FormatRequestResult(false, true, updated, null);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            return new FormatRequestResult(true, false, null, "格式化请求超时");
        }
        catch (OperationCanceledException ex)
        {
            return new FormatRequestResult(true, false, null,
                string.IsNullOrWhiteSpace(ex.Message) ? "格式化请求已取消" : ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            return new FormatRequestResult(true, false, null, ex.Message);
        }
    }
}
