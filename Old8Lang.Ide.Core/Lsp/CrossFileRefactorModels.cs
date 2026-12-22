namespace Old8Lang.Ide.Core.Lsp;

/// <summary>跨文件重构编辑项的确定性分级（适配动态类型语言语义）。</summary>
public enum RefactorCertainty
{
    /// <summary>静态绑定已证明，默认勾选。</summary>
    Proven,

    /// <summary>动态类型接收者或逃逸引用推测命中，默认不勾选，需人工复核。</summary>
    DynamicUncertain,

    /// <summary>只读包、命名冲突或语法错误导致的硬阻断。</summary>
    Blocked
}

public sealed record RefactorEditItem(
    string EditId,
    LspRange Range,
    string OriginalText,
    string NewText,
    RefactorCertainty Certainty,
    bool DefaultSelected,
    string Category,
    string Explanation);

public sealed record RefactorFileChange(
    string Uri,
    string RelativePath,
    int? ExpectedVersion,
    IReadOnlyList<RefactorEditItem> Edits,
    string? NewUri = null,
    bool IsCreate = false,
    bool IsDelete = false);

public sealed record RefactorPlan(
    string PlanId,
    string Kind,
    string Title,
    bool IsWorkspaceIndexComplete,
    string? IndexIncompleteReason,
    IReadOnlyList<RefactorFileChange> FileChanges,
    IReadOnlyList<string> BlockingReasons)
{
    public int ProvenCount => FileChanges.Sum(f => f.Edits.Count(e => e.Certainty == RefactorCertainty.Proven));
    public int UncertainCount => FileChanges.Sum(f => f.Edits.Count(e => e.Certainty == RefactorCertainty.DynamicUncertain));
    public bool HasBlockers => BlockingReasons.Count > 0 || FileChanges.Any(f => f.Edits.Any(e => e.Certainty == RefactorCertainty.Blocked));
}
