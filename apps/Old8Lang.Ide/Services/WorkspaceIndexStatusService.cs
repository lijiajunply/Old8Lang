using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.Services;

/// <summary>工作区索引状态读取与显示所需的宿主状态和回调。</summary>
public interface IWorkspaceIndexStatusHost
{
    string WorkspaceIndexStatusText { get; set; }
    string WorkspaceIndexDetailText { get; set; }
    bool WorkspaceIndexIncomplete { get; set; }
    string StatusBarMessage { get; set; }
    void AppendBuildLog(string line);
    void RefreshSettingsWorkspaceIndexStatus();
    void NotifyServiceHealthTooltipChanged();
}

/// <summary>
/// 工作区索引状态编排：从 LSP 获取索引徽标/提示文本与完整性，支持显示状态、继续索引、重建索引及设置面板同步。
/// </summary>
public sealed class WorkspaceIndexStatusService(
    LspClient lspClient,
    IWorkspaceIndexStatusHost host)
{
    public async Task RefreshWorkspaceIndexStatusAsync()
    {
        if (!lspClient.IsRunning)
        {
            host.WorkspaceIndexStatusText = "索引: 未连接";
            host.WorkspaceIndexDetailText = "";
            host.WorkspaceIndexIncomplete = false;
            host.RefreshSettingsWorkspaceIndexStatus();
            return;
        }

        try
        {
            var status = await lspClient.RequestWorkspaceIndexStatusAsync();
            host.WorkspaceIndexStatusText = WorkspaceIndexStatusFormatter.FormatBadge(status);
            host.WorkspaceIndexDetailText = WorkspaceIndexStatusFormatter.FormatTooltip(status);
            host.WorkspaceIndexIncomplete = !status.IsComplete;
            host.NotifyServiceHealthTooltipChanged();
            host.RefreshSettingsWorkspaceIndexStatus();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            host.WorkspaceIndexStatusText = "索引: 状态不可用";
            host.WorkspaceIndexDetailText = "";
            host.AppendBuildLog($"[LSP] 读取工作区索引状态失败：{ex.Message}");
            host.RefreshSettingsWorkspaceIndexStatus();
        }
    }

    public async Task ShowWorkspaceIndexStatusAsync()
    {
        await RefreshWorkspaceIndexStatusAsync();
        if (!lspClient.IsRunning)
        {
            host.StatusBarMessage = "Old8Lang 语言服务器未连接，无法读取工作区索引状态";
            return;
        }

        try
        {
            var status = await lspClient.RequestWorkspaceIndexStatusAsync();
            host.WorkspaceIndexStatusText = WorkspaceIndexStatusFormatter.FormatBadge(status);
            host.StatusBarMessage = WorkspaceIndexStatusFormatter.FormatBadge(status);
            host.WorkspaceIndexDetailText = WorkspaceIndexStatusFormatter.FormatTooltip(status);
            host.WorkspaceIndexIncomplete = !status.IsComplete;
            host.NotifyServiceHealthTooltipChanged();
            host.AppendBuildLog(WorkspaceIndexStatusFormatter.FormatTooltip(status).Replace("\n", " | "));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            host.StatusBarMessage = $"读取工作区索引状态失败：{ex.Message}";
        }
    }

    public async Task ContinueWorkspaceIndexAsync()
    {
        if (!lspClient.IsRunning)
        {
            host.StatusBarMessage = "Old8Lang 语言服务器未连接，无法继续索引工作区";
            return;
        }

        try
        {
            var status = await lspClient.ContinueWorkspaceIndexingAsync();
            host.WorkspaceIndexStatusText = WorkspaceIndexStatusFormatter.FormatBadge(status);
            host.WorkspaceIndexDetailText = WorkspaceIndexStatusFormatter.FormatTooltip(status);
            host.WorkspaceIndexIncomplete = !status.IsComplete;
            host.NotifyServiceHealthTooltipChanged();
            host.StatusBarMessage = $"索引预算已扩展到 {status.FileBudget}，当前已索引 {status.IndexedFileCount} 个文件";
            host.AppendBuildLog($"[LSP] 继续索引：{WorkspaceIndexStatusFormatter.FormatTooltip(status).Replace("\n", " | ")}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            host.StatusBarMessage = $"继续索引失败：{ex.Message}";
        }
        finally
        {
            host.RefreshSettingsWorkspaceIndexStatus();
        }
    }

    public async Task RebuildWorkspaceIndexAsync()
    {
        if (!lspClient.IsRunning)
        {
            host.StatusBarMessage = "Old8Lang 语言服务器未连接，无法重建工作区索引";
            return;
        }

        try
        {
            var status = await lspClient.RebuildWorkspaceIndexAsync();
            host.WorkspaceIndexStatusText = WorkspaceIndexStatusFormatter.FormatBadge(status);
            host.WorkspaceIndexDetailText = WorkspaceIndexStatusFormatter.FormatTooltip(status);
            host.WorkspaceIndexIncomplete = !status.IsComplete;
            host.NotifyServiceHealthTooltipChanged();
            host.StatusBarMessage = $"工作区索引已重建，共 {status.IndexedFileCount} 个文件";
            host.AppendBuildLog($"[LSP] 重建索引：{WorkspaceIndexStatusFormatter.FormatTooltip(status).Replace("\n", " | ")}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            host.StatusBarMessage = $"重建工作区索引失败：{ex.Message}";
        }
        finally
        {
            host.RefreshSettingsWorkspaceIndexStatus();
        }
    }
}
