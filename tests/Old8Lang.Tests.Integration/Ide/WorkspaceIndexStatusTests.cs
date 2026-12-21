using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Tests.Integration.Ide;

public class WorkspaceIndexStatusTests
{
    private static WorkspaceIndexStatusDto Status(
        int indexed = 4,
        int budget = 1000,
        int broken = 0,
        bool truncated = false,
        bool scanErrors = false,
        bool complete = true)
    {
        return new WorkspaceIndexStatusDto(
            ["/workspace/项目 A"],
            budget,
            indexed,
            1,
            indexed,
            broken,
            truncated,
            scanErrors,
            complete,
            new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void Formatter_ReportsCompleteAndAttentionStates()
    {
        var complete = Status();
        Assert.Equal(false, WorkspaceIndexStatusFormatter.NeedsAttention(complete));
        Assert.Equal("索引: 4 个文件", WorkspaceIndexStatusFormatter.FormatBadge(complete));

        var truncated = Status(indexed: 2, budget: 2, truncated: true, complete: false);
        Assert.Equal(true, WorkspaceIndexStatusFormatter.NeedsAttention(truncated));
        Assert.Contains("未完成", WorkspaceIndexStatusFormatter.FormatBadge(truncated));
        Assert.Contains("预算 2", WorkspaceIndexStatusFormatter.FormatBadge(truncated));
        Assert.Contains("继续索引", WorkspaceIndexStatusFormatter.FormatTooltip(truncated));

        var scanError = Status(scanErrors: true, complete: false);
        Assert.Contains("扫描有错误", WorkspaceIndexStatusFormatter.FormatBadge(scanError));

        var broken = Status(broken: 2, complete: false);
        Assert.Equal(true, WorkspaceIndexStatusFormatter.NeedsAttention(broken));
        Assert.Contains("无法解析", WorkspaceIndexStatusFormatter.FormatBadge(broken));
        Assert.Contains("无法完整解析", WorkspaceIndexStatusFormatter.FormatTooltip(broken));

        var withPackages = Status() with { InstalledPackageCount = 3 };
        Assert.Contains("已索引依赖包", WorkspaceIndexStatusFormatter.FormatTooltip(withPackages));
        Assert.Contains("3", WorkspaceIndexStatusFormatter.FormatTooltip(withPackages));

        Assert.Equal("索引: 未连接", WorkspaceIndexStatusFormatter.FormatBadge(null));
        Assert.Contains("未就绪", WorkspaceIndexStatusFormatter.FormatTooltip(null));
    }

    [Fact]
    public void CommandRegistry_ExposesIndexStatusCommands()
    {
        var registry = IdeCommandRegistry.CreateDefault();
        var disconnected = new IdeCommandContext { IsMacOs = true };
        var connected = new IdeCommandContext { IsLspRunning = true, IsMacOs = true };

        var show = registry.Find(IdeCommandRegistry.ServiceShowIndexStatus);
        Assert.NotNull(show); Assert.NotSame(null, show);
        Assert.Equal(true, registry.Evaluate(IdeCommandRegistry.ServiceShowIndexStatus, disconnected).CanExecute);
        Assert.Equal(false, registry.Evaluate(IdeCommandRegistry.ServiceContinueIndex, disconnected).CanExecute);
        Assert.Equal(true, registry.Evaluate(IdeCommandRegistry.ServiceContinueIndex, connected).CanExecute);
        Assert.Equal(false, registry.Evaluate(IdeCommandRegistry.ServiceRebuildIndex, disconnected).CanExecute);
        Assert.Equal(true, registry.Evaluate(IdeCommandRegistry.ServiceRebuildIndex, connected).CanExecute);
    }
}
