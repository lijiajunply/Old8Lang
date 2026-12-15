using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// 把语言服务器返回的工作区索引状态格式化为状态栏与工具提示文本。
/// </summary>
public static class WorkspaceIndexStatusFormatter
{
    public static bool NeedsAttention(WorkspaceIndexStatusDto status)
    {
        return !status.IsComplete || status.BrokenFileCount > 0;
    }

    public static string FormatBadge(WorkspaceIndexStatusDto? status)
    {
        if (status is null)
        {
            return "索引: 未连接";
        }

        if (status.IsTruncated)
        {
            return $"索引: {status.IndexedFileCount} 个文件（预算 {status.FileBudget}，未完成）";
        }

        if (status.HasScanErrors)
        {
            return $"索引: {status.IndexedFileCount} 个文件（扫描有错误）";
        }

        if (status.BrokenFileCount > 0)
        {
            return $"索引: {status.IndexedFileCount} 个文件（{status.BrokenFileCount} 个无法解析）";
        }

        return $"索引: {status.IndexedFileCount} 个文件";
    }

    public static string FormatTooltip(WorkspaceIndexStatusDto? status)
    {
        if (status is null)
        {
            return "工作区索引尚未就绪";
        }

        var lines = new List<string>
        {
            FormatBadge(status),
            $"磁盘 {status.DiskFileCount} / 打开 {status.OpenDocumentCount}（预算 {status.FileBudget}）",
            $"状态：{(status.IsComplete ? "完整" : "未完成")}"
        };

        if (status.IsTruncated)
        {
            lines.Add("预算用尽：可在设置「语言服务与诊断」或命令面板继续索引 / 重建索引");
        }

        if (status.BrokenFileCount > 0)
        {
            lines.Add($"无法完整解析：{status.BrokenFileCount} 个文件");
        }

        if (status.Roots.Count > 0)
        {
            lines.Add($"根目录：{string.Join("、", status.Roots)}");
        }

        if (status.InstalledPackageCount > 0)
        {
            lines.Add($"已索引依赖包：{status.InstalledPackageCount} 个");
        }

        return string.Join("\n", lines);
    }
}
