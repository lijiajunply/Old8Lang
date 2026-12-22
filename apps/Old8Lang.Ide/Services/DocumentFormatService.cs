using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>文档格式化编排所需的宿主状态与界面回调。</summary>
public interface IFormattedDocumentHost
{
    IdeSettings CurrentSettings { get; }
    bool IsLspRequestAvailable { get; }
    IReadOnlyCollection<DocumentTabViewModel> OpenTabs { get; }
    DocumentTabViewModel? ActiveTab { get; }
    string StatusBarMessage { get; set; }
    void AppendBuildLog(string line);
    void OnActiveDocumentTextChanged(DocumentTabViewModel tab);
    void RefreshLocalDocumentState(DocumentTabViewModel tab);
    void NotifyFormattingStarted(DocumentTabViewModel tab);
    void NotifyFormattingApplied(DocumentTabViewModel tab);
}

/// <summary>
/// 文档格式化编排：保存前自动格式化、当前文档格式化、结果过期/外部修改校验、
/// 格式化编辑应用及格式化事件通知。
/// </summary>
public sealed class DocumentFormatService(
    DocumentFormattingService formattingService,
    IFormattedDocumentHost host)
{
    public sealed record SaveFormatOutcome(bool Abort, string? SkipReason = null, string? AbortMessage = null)
    {
        public static SaveFormatOutcome Proceed(string? skipReason = null) => new(false, skipReason);
        public static SaveFormatOutcome Stop(string message) => new(true, null, message);
    }

    public async Task<SaveFormatOutcome> PrepareSaveFormattingAsync(DocumentTabViewModel tab)
    {
        if (!host.CurrentSettings.Editor.FormatOnSave || !tab.IsOld8File)
        {
            return SaveFormatOutcome.Proceed();
        }

        if (!host.IsLspRequestAvailable)
        {
            return SaveFormatOutcome.Proceed("语言服务器未连接");
        }

        if (!host.OpenTabs.Contains(tab) || tab.IsReadOnly)
        {
            return SaveFormatOutcome.Stop("文档已关闭或只读，已停止本次保存；请重新保存。");
        }

        var target = formattingService.CaptureTarget(
            tab,
            host.CurrentSettings.Editor.TabSize,
            host.CurrentSettings.Editor.ConvertTabsToSpaces);
        if (ReferenceEquals(host.ActiveTab, tab))
        {
            host.NotifyFormattingStarted(tab);
        }

        var result = await formattingService.RequestFormatEditsAsync(target, CancellationToken.None);
        if (result.Failed)
        {
            if (!formattingService.IsTargetCurrent(target, host.OpenTabs, host.ActiveTab, requireActive: false))
            {
                return SaveFormatOutcome.Stop("文档在格式化等待期间已更改、关闭或另存，已停止本次保存；请重新保存。");
            }

            if (tab.CheckExternalModification())
            {
                return SaveFormatOutcome.Stop("磁盘文件已被外部修改，已暂停保存；草稿保留在缓冲区。");
            }

            host.AppendBuildLog($"[FormatOnSave] 自动格式化失败，已继续保存：{result.Error}");
            return SaveFormatOutcome.Proceed(result.Error ?? "格式化失败");
        }

        if (!formattingService.IsTargetCurrent(target, host.OpenTabs, host.ActiveTab, requireActive: false))
        {
            return SaveFormatOutcome.Stop("文档在格式化等待期间已更改、关闭或另存，已停止本次保存；请重新保存。");
        }

        if (tab.CheckExternalModification())
        {
            return SaveFormatOutcome.Stop("磁盘文件已被外部修改，已暂停保存；草稿保留在缓冲区。");
        }

        if (!result.HasEdits || string.Equals(result.UpdatedText, target.Text, StringComparison.Ordinal))
        {
            return SaveFormatOutcome.Proceed();
        }

        if (!TryApplyFormattedTarget(target, result.UpdatedText!, out var applyError))
        {
            return SaveFormatOutcome.Proceed(applyError ?? "格式化结果无法应用");
        }

        if (tab.IsReadOnly)
        {
            return SaveFormatOutcome.Stop("文档已变为只读，已停止本次保存；请重新保存。");
        }

        if (!host.OpenTabs.Contains(tab) ||
            !ReferenceEquals(tab.Document, target.Document) ||
            !string.Equals(tab.Document.Text, result.UpdatedText, StringComparison.Ordinal))
        {
            return SaveFormatOutcome.Stop("文档在应用格式化后发生变化，已停止本次保存；请重新保存。");
        }

        if (tab.CheckExternalModification())
        {
            return SaveFormatOutcome.Stop("磁盘文件已被外部修改，已暂停保存；草稿保留在缓冲区。");
        }

        if (ReferenceEquals(host.ActiveTab, tab))
        {
            host.NotifyFormattingApplied(tab);
        }

        return SaveFormatOutcome.Proceed();
    }

    public async Task FormatActiveDocumentAsync()
    {
        if (host.ActiveTab is not { IsOld8File: true, IsReadOnly: false } tab) return;
        if (!host.IsLspRequestAvailable)
        {
            host.StatusBarMessage = "格式化失败：语言服务器未连接";
            return;
        }

        var target = formattingService.CaptureTarget(
            tab,
            host.CurrentSettings.Editor.TabSize,
            host.CurrentSettings.Editor.ConvertTabsToSpaces);
        host.NotifyFormattingStarted(tab);
        var result = await formattingService.RequestFormatEditsAsync(target, CancellationToken.None);
        if (result.Failed)
        {
            host.StatusBarMessage = $"格式化失败：{result.Error}";
            return;
        }

        if (!formattingService.IsTargetCurrent(target, host.OpenTabs, host.ActiveTab, requireActive: true))
        {
            host.StatusBarMessage = "已丢弃过期的格式化结果。";
            return;
        }

        if (tab.CheckExternalModification())
        {
            tab.LocalStatusMessage = "磁盘文件已被外部修改，已暂停格式化；草稿保留在缓冲区。";
            host.StatusBarMessage = "磁盘文件已被外部修改，未应用格式化结果。";
            return;
        }

        if (!result.HasEdits || string.Equals(result.UpdatedText, target.Text, StringComparison.Ordinal))
        {
            host.StatusBarMessage = "文档无需格式化";
            return;
        }

        if (!TryApplyFormattedTarget(target, result.UpdatedText!, out var applyError))
        {
            host.StatusBarMessage = $"格式化失败：{applyError}";
            return;
        }

        host.NotifyFormattingApplied(tab);
        host.StatusBarMessage = "已格式化文档";
    }

    private bool TryApplyFormattedTarget(DocumentFormattingService.FormatTarget target, string updated, out string? error)
    {
        error = null;
        if (!host.OpenTabs.Contains(target.Tab) || !ReferenceEquals(target.Tab.Document, target.Document))
        {
            error = "目标文档已关闭或更换。";
            return false;
        }

        if (target.Tab.DocumentVersion != target.Version ||
            !string.Equals(target.Document.Text, target.Text, StringComparison.Ordinal))
        {
            error = "目标文档内容已变化。";
            return false;
        }

        if (target.Tab.IsReadOnly)
        {
            error = "目标文档为只读。";
            return false;
        }

        if (string.Equals(updated, target.Text, StringComparison.Ordinal))
        {
            return true;
        }

        var versionBefore = target.Tab.DocumentVersion;
        target.Document.UndoStack.StartUndoGroup();
        try
        {
            target.Document.Replace(0, target.Document.TextLength, updated);
        }
        finally
        {
            target.Document.UndoStack.EndUndoGroup();
        }

        if (target.Tab.DocumentVersion == versionBefore)
        {
            host.OnActiveDocumentTextChanged(target.Tab);
        }

        host.RefreshLocalDocumentState(target.Tab);
        return true;
    }
}
