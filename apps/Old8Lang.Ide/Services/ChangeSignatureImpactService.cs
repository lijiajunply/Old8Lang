using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>签名影响预览与应用所需的宿主状态和回调。</summary>
public interface IChangeSignatureImpactHost
{
    DocumentTabViewModel? ActiveTab { get; }
    DocumentTabViewModel? FindOpenTabByPath(string path);
    bool IsLspRequestAvailable { get; }
    string StatusBarMessage { get; set; }
    Task<bool> ApplyWorkspaceEditSafelyAsync(LspWorkspaceEdit edit);
}

/// <summary>
/// 参数改名签名影响编排：请求语言服务签名影响预览，并构建/应用工作区编辑及状态提示。
/// </summary>
public sealed class ChangeSignatureImpactService(
    ILspFeatureGateway lspFeatureGateway,
    IChangeSignatureImpactHost host)
{
    public async Task<LspChangeSignatureImpactResult?> RequestImpactAsync(
        int line,
        int character,
        string? parameterName = null,
        string? newName = null,
        CancellationToken cancellationToken = default,
        string? filePath = null)
    {
        var tab = string.IsNullOrWhiteSpace(filePath)
            ? host.ActiveTab
            : host.FindOpenTabByPath(filePath) ?? host.ActiveTab;
        if (tab is not { IsOld8File: true } || !host.IsLspRequestAvailable)
        {
            return null;
        }

        try
        {
            return await lspFeatureGateway.RequestChangeSignatureImpactAsync(
                tab.FilePath,
                line,
                character,
                parameterName,
                newName,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            host.StatusBarMessage = $"获取签名影响失败：{ex.Message}";
            return null;
        }
    }

    public async Task<bool> ApplyImpactAsync(LspChangeSignatureImpactResult? result)
    {
        var edit = SignatureImpactPresenter.BuildWorkspaceEdit(result);
        if (edit is null)
        {
            var reason = result is null
                ? "缺少签名影响预览，无法应用。"
                : SignatureImpactPresenter.Present(result).ApplyDisabledReason ?? "当前签名变更无法应用。";
            host.StatusBarMessage = reason;
            return false;
        }

        var ok = await host.ApplyWorkspaceEditSafelyAsync(edit);
        if (ok)
        {
            host.StatusBarMessage = $"已应用参数改名（影响 {edit.AffectedFileCount} 个文件）";
        }

        return ok;
    }
}
