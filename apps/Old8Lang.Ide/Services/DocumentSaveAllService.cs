using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>
/// 全部保存编排：按标签顺序校验项目配置与外部修改、执行保存前格式化、保存文档，
/// 遇冲突/失败立即中止并汇总状态栏文案。
/// </summary>
public sealed class DocumentSaveAllService(
    Func<IReadOnlyList<DocumentTabViewModel>> openTabsProvider,
    Func<DocumentTabViewModel, Task<(bool Abort, string? SkipReason, string? AbortMessage)>> prepareSaveFormattingAsync,
    Func<DocumentTabViewModel, Task> saveTabAsync,
    Action<string> setStatusBar)
{
    public async Task SaveAllAsync()
    {
        var dirtyTabs = openTabsProvider().Where(t => t.IsDirty && !t.IsReadOnly).ToList();
        if (dirtyTabs.Count == 0)
        {
            setStatusBar("没有未保存的文档");
            return;
        }

        var savedTitles = new List<string>();
        var formatSkips = new List<string>();
        string? failureTitle = null;
        string? failureKind = null;
        string? failureDetail = null;
        var unprocessed = new List<string>();

        for (var i = 0; i < dirtyTabs.Count; i++)
        {
            var tab = dirtyTabs[i];
            if (tab.IsProjectConfig && !ProjectConfigValidator.TryValidate(tab.Document.Text, out var configError))
            {
                tab.LocalStatusMessage = $"项目配置无法保存：{configError}";
                failureTitle = tab.Title;
                failureKind = "配置无效";
                failureDetail = configError;
                unprocessed.AddRange(dirtyTabs.Skip(i + 1).Select(t => t.Title));
                break;
            }

            if (tab.CheckExternalModification())
            {
                tab.LocalStatusMessage = "磁盘文件已被外部修改，已暂停批量保存；请重载或覆盖保存后重试。";
                failureTitle = tab.Title;
                failureKind = "外部修改冲突";
                failureDetail = "未强制覆盖，草稿保留在缓冲区";
                unprocessed.AddRange(dirtyTabs.Skip(i + 1).Select(t => t.Title));
                break;
            }

            try
            {
                var formatOutcome = await prepareSaveFormattingAsync(tab);
                if (formatOutcome.Abort)
                {
                    tab.LocalStatusMessage = $"{formatOutcome.AbortMessage}（草稿保留在缓冲区）";
                    failureTitle = tab.Title;
                    failureKind = "保存中止";
                    failureDetail = formatOutcome.AbortMessage;
                    unprocessed.AddRange(dirtyTabs.Skip(i + 1).Select(t => t.Title));
                    break;
                }

                await saveTabAsync(tab);
                if (formatOutcome.SkipReason is { } skipReason)
                {
                    tab.LocalStatusMessage = $"已保存到磁盘（已跳过格式化：{skipReason}）。";
                    formatSkips.Add($"{tab.Title}（{skipReason}）");
                }
                else
                {
                    tab.LocalStatusMessage = "已保存到磁盘。";
                }

                savedTitles.Add(tab.Title);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
            {
                tab.LocalStatusMessage = $"保存失败：{ex.Message}（草稿保留在缓冲区）";
                failureTitle = tab.Title;
                failureKind = "保存失败";
                failureDetail = ex.Message;
                unprocessed.AddRange(dirtyTabs.Skip(i + 1).Select(t => t.Title));
                break;
            }
        }

        setStatusBar(FormatSaveAllStatus(savedTitles, failureTitle, failureKind, failureDetail, unprocessed, formatSkips));
    }

    internal static string FormatSaveAllStatus(
        IReadOnlyList<string> savedTitles,
        string? failureTitle,
        string? failureKind,
        string? failureDetail,
        IReadOnlyList<string> unprocessed,
        IReadOnlyList<string>? formatSkips = null)
    {
        var savedPart = savedTitles.Count > 0
            ? $"已保存 {savedTitles.Count} 个文档（{string.Join("、", savedTitles)}）"
            : "";
        var skipPart = formatSkips is { Count: > 0 }
            ? $"；跳过格式化：{string.Join("、", formatSkips)}"
            : "";
        if (failureTitle is null)
        {
            return savedPart.Length == 0 ? "没有未保存的文档" : $"全部保存完成：{savedPart}{skipPart}";
        }

        var prefix = savedPart.Length == 0 ? "" : $"{savedPart}；";
        var detail = string.IsNullOrWhiteSpace(failureDetail) ? "" : $"：{failureDetail}";
        var pending = unprocessed.Count == 0 ? "无其他未处理文档" : $"未处理：{string.Join("、", unprocessed)}";
        return $"全部保存已停止：{prefix}{failureTitle} {failureKind}{detail}；{pending}{skipPart}";
    }
}
