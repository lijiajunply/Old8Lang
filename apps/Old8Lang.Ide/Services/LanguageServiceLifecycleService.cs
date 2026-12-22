using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Worker;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>语言服务/Worker 生命周期重启所需的宿主状态与回调。</summary>
public interface ILanguageServiceLifecycleHost
{
    IReadOnlyList<DocumentTabViewModel> OpenTabs { get; }
    DocumentTabViewModel? ActiveTab { get; }
    string LspStatusText { get; set; }
    string WorkerStatusText { get; set; }
    void OnLspStopped();
    Task PushProjectConfigurationAsync();
    Task RefreshDocumentDecorationsAsync(DocumentTabViewModel tab);
    void AppendBuildLog(string line);
}

/// <summary>
/// 语言服务与 Tooling Worker 生命周期编排：停止并强制重启 LSP 后重开源码文档、
/// 推送项目配置并刷新活动文档智能提示/装饰；重启 Worker 并更新状态与日志。
/// </summary>
public sealed class LanguageServiceLifecycleService(
    LspClient lspClient,
    LspDocumentSessionService lspDocumentSession,
    WorkspaceService workspaceService,
    ToolingWorkerClient workerClient,
    ILanguageServiceLifecycleHost host)
{
    public async Task RestartLspAsync()
    {
        var sourceTabs = host.OpenTabs.Where(t => t.IsOld8File && !t.IsReadOnly).ToList();
        if (sourceTabs.Count == 0)
        {
            host.LspStatusText = "LSP: 未启动（首次打开 .old8 时启动）";
            return;
        }

        foreach (var tab in host.OpenTabs)
        {
            tab.IsLspOpened = false;
        }

        host.OnLspStopped();
        await lspDocumentSession.EnsureStartedAsync(workspaceService.Current.RootDirectory, forceRestart: true);
        if (!lspClient.IsRunning)
        {
            return;
        }

        foreach (var tab in sourceTabs)
        {
            await lspClient.DidOpenAsync(tab.FilePath, tab.Document.Text, tab.DocumentVersion);
            tab.IsLspOpened = true;
        }

        await host.PushProjectConfigurationAsync();
        if (host.ActiveTab is not null)
        {
            await lspDocumentSession.RefreshActiveDocumentIntelligenceAsync(host.ActiveTab);
            await host.RefreshDocumentDecorationsAsync(host.ActiveTab);
        }
    }

    public async Task RestartWorkerAsync()
    {
        await workerClient.StartAsync(workspaceService.Current.RootDirectory);
        host.WorkerStatusText = workerClient.IsRunning ? "Worker: 运行中" : "Worker: 待命";
        host.AppendBuildLog("[Worker] 已重启 Tooling Worker。");
    }
}
