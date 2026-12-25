using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.ProjectManagement;

namespace Old8Lang.Ide.Services;

/// <summary>信任询问所需的宿主状态与回调。</summary>
public interface IProjectTrustHost
{
    /// <summary>询问是否信任项目；参数为项目目录和将要加载的插件。界面尚未就绪时为空。</summary>
    Func<string, IReadOnlyList<string>, Task<bool>>? ConfirmProjectTrustAsync { get; }

    IReadOnlyList<string> CollectConfiguredProjectRoots();
    string? CurrentProjectRoot { get; }
    string StatusBarMessage { get; set; }
}

/// <summary>
/// 决定哪些项目可以在编辑器中运行 DSL 插件：对配置了插件且没有决定的项目询问一次，并把结果告诉语言服务器
/// </summary>
public sealed class ProjectTrustService(LspClient lspClient, ProjectTrustStore store, IProjectTrustHost host)
{
    private bool _isAsking;

    /// <summary>先发送已有的决定，再询问尚未决定的项目</summary>
    public async Task SyncAsync()
    {
        await NotifyAsync();
        if (_isAsking || host.ConfirmProjectTrustAsync is null)
        {
            return;
        }

        foreach (var root in host.CollectConfiguredProjectRoots())
        {
            if (store.Get(root) is null && DescribePlugins(root) is { Count: > 0 } plugins)
            {
                await AskAsync(root, plugins);
            }
        }
    }

    /// <summary>重新询问当前项目，用于授予或撤销信任</summary>
    public async Task ChangeAsync()
    {
        if (host.CurrentProjectRoot is not { } root || DescribePlugins(root) is not { Count: > 0 } plugins)
        {
            host.StatusBarMessage = "当前项目没有配置 DSL 插件，不需要信任";
            return;
        }

        if (!_isAsking && host.ConfirmProjectTrustAsync is not null)
        {
            await AskAsync(root, plugins);
        }
    }

    private async Task AskAsync(string root, IReadOnlyList<string> plugins)
    {
        _isAsking = true;
        try
        {
            var trusted = await host.ConfirmProjectTrustAsync!(root, plugins);
            var saved = store.Set(root, trusted);
            host.StatusBarMessage = (trusted ? "已信任项目，DSL 编辑功能可用" : "未信任项目，不会加载 DSL 插件") +
                                    (saved ? "" : "（无法保存，仅本次有效）");
        }
        finally
        {
            _isAsking = false;
        }

        await NotifyAsync();
    }

    private async Task NotifyAsync()
    {
        if (!lspClient.IsRunning)
        {
            return;
        }

        try
        {
            await lspClient.NotifyWorkspaceTrustAsync(store.TrustedRoots);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            host.StatusBarMessage = $"无法同步项目信任状态：{ex.Message}";
        }
    }

    /// <summary>列出将要加载的包，只读取项目清单</summary>
    private static List<string> DescribePlugins(string root)
    {
        if (ProjectConfig.LoadFromDirectory(root) is not { } config)
        {
            return [];
        }

        return
        [
            .. config.Old8Lang.Plugins.Select(plugin =>
            {
                var version = config.References.FirstOrDefault(item => item.PackageId == plugin.PackageId)?.Version ?? "未声明版本";
                return $"{plugin.PackageId}@{version} / {plugin.EntryAssembly}";
            })
        ];
    }
}
