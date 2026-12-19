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

/// <summary>补全接受的键盘策略：只有用户明确选择（方向键）才用 Enter 接受；否则 Enter 交还换行。</summary>
public static class CompletionAcceptancePolicy
{
    public static bool ShouldAcceptEnter(bool hasExplicitSelection)
        => hasExplicitSelection;

    public static bool MarksExplicitSelection(string key)
        => key is "Up" or "Down" or "PageUp" or "PageDown";
}
