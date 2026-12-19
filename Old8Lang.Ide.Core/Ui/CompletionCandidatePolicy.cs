using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Ide.Core.Ui;

/// <summary>自动补全与显式补全的候选取舍：仅按候选种类隐藏片段，不误删带占位函数。</summary>
public static class CompletionCandidatePolicy
{
    public const int SnippetKind = 15;

    public static IReadOnlyList<LspCompletionItem> Filter(
        IReadOnlyList<LspCompletionItem>? items,
        bool includeSnippets)
    {
        if (items is null || items.Count == 0)
        {
            return [];
        }

        return includeSnippets
            ? items
            : items.Where(item => item.Kind != SnippetKind).ToList();
    }

    /// <summary>
    /// 手动补全同时合并本地片段与 LSP 片段时，若本地片段已有同名片段，移除 LSP 重复项，
    /// 保留本地片段带完整占位符编辑信息的条目；其它同名不同标签或非片段候选不受影响。
    /// </summary>
    public static IReadOnlyList<LspCompletionItem> RemoveLocalSnippetDuplicates(
        IReadOnlyList<LspCompletionItem>? items,
        IEnumerable<string>? localSnippetLabels)
    {
        if (items is null || items.Count == 0)
        {
            return [];
        }

        if (localSnippetLabels is null)
        {
            return items;
        }

        var labels = new HashSet<string>(localSnippetLabels, StringComparer.Ordinal);
        if (labels.Count == 0)
        {
            return items;
        }

        return items
            .Where(item => item.Kind != SnippetKind || !labels.Contains(item.Label))
            .ToList();
    }
}

public enum CompletionRequestStatus
{
    Success,
    Canceled,
    ServiceNotReady,
    Failed
}

public sealed record CompletionRequestOutcome(
    CompletionRequestStatus Status,
    IReadOnlyList<LspCompletionItem> Items,
    bool IsIncomplete)
{
    public static CompletionRequestOutcome Success(LspCompletionList list) =>
        new(CompletionRequestStatus.Success, list.Items, list.IsIncomplete);

    public static readonly CompletionRequestOutcome Canceled =
        new(CompletionRequestStatus.Canceled, [], false);
    public static readonly CompletionRequestOutcome NotReady =
        new(CompletionRequestStatus.ServiceNotReady, [], false);
    public static readonly CompletionRequestOutcome Failed =
        new(CompletionRequestStatus.Failed, [], false);
}

/// <summary>补全状态提示策略：取消永远静默，自动模式不打扰，手动模式区分无结果与失败原因。</summary>
public static class CompletionStatusPresenter
{
    public const string NoResultMessage = "当前位置没有补全候选。";
    public const string NotReadyMessage = "语言服务尚未就绪，请稍候再试。";
    public const string FailedMessage = "获取补全失败，请稍后重试。";

    public static string? ForOutcome(
        CompletionRequestOutcome outcome,
        bool manual,
        bool hasLocalSnippets = false)
    {
        if (outcome.Status == CompletionRequestStatus.Canceled)
        {
            return null;
        }

        if (!manual)
        {
            return null;
        }

        return outcome.Status switch
        {
            CompletionRequestStatus.ServiceNotReady => NotReadyMessage,
            CompletionRequestStatus.Failed => FailedMessage,
            CompletionRequestStatus.Success when outcome.Items.Count == 0 && !hasLocalSnippets => NoResultMessage,
            _ => null
        };
    }
}

/// <summary>
/// 补全接受的键盘策略：补全弹窗打开时 Enter 直接接受当前高亮项；没有高亮项时接受首项，
/// 仅当候选列表为空时才交还换行。Tab 同样接受当前高亮项（无高亮项时回退首项）。
/// </summary>
public static class CompletionAcceptancePolicy
{
    public static bool ShouldAcceptEnter(int candidateCount)
        => candidateCount > 0;

    public static bool ShouldSelectFirstItem(bool hasSelection)
        => !hasSelection;
}
