using Old8Lang.Ide.Core.Documents;

namespace Old8Lang.Ide.Core.Ui;

public readonly record struct EditorContextSelection(int Anchor, int Active, bool HasSelection);

/// <summary>
/// 编辑器文本右键的目标选区规则：点在选区内保留原方向和活动端；
/// 点在选区外（含半开区间终点）只定位光标并清空旧选区，不猜测最近符号。
/// </summary>
public static class EditorContextSelectionResolver
{
    public static EditorContextSelection ResolveRightClick(
        int pointerOffset,
        int anchor,
        int active,
        bool hasSelection,
        int documentLength)
    {
        var length = Math.Max(0, documentLength);
        var offset = Math.Clamp(pointerOffset, 0, length);
        var clampedAnchor = Math.Clamp(anchor, 0, length);
        var clampedActive = Math.Clamp(active, 0, length);
        if (!hasSelection || clampedAnchor == clampedActive)
        {
            return new EditorContextSelection(offset, offset, false);
        }

        var start = Math.Min(clampedAnchor, clampedActive);
        var end = Math.Max(clampedAnchor, clampedActive);
        return offset >= start && offset < end
            ? new EditorContextSelection(clampedAnchor, clampedActive, true)
            : new EditorContextSelection(offset, offset, false);
    }
}

public enum EditorContextMenuCommand
{
    Undo,
    Redo,
    Cut,
    Copy,
    Paste,
    Delete,
    SelectAll,
    RunRegisteredCommand,
    GoToDefinition,
    FindReferences,
    RenameSymbol,
    ShowQuickDocumentation,
    RunSelectionInSession,
    RunCurrentFile,
    DebugCurrentFile
}

public sealed record EditorContextMenuItem(
    string Header,
    EditorContextMenuCommand Command,
    bool CanExecute,
    string? DisabledReason = null,
    string? ShortcutHint = null,
    string? CommandId = null);

public sealed record EditorContextMenuGroup(IReadOnlyList<EditorContextMenuItem> Items);

public sealed record EditorNativeEditAvailability(
    bool CanUndo,
    bool CanRedo,
    bool CanCut,
    bool CanCopy,
    bool CanPaste,
    bool CanDelete,
    bool CanSelectAll);

public sealed record EditorContextRunAvailability(bool HasSelection, bool HasExistingFile);

/// <summary>
/// 文本右键基础组：原生编辑命令立即可用；源码命令复用注册表的可用性、
/// 禁用理由与当前预设快捷键，避免菜单另造一套判断。
/// </summary>
public static class EditorContextMenuModel
{
    private static readonly string[] SourceCommandIds =
    [
        IdeCommandRegistry.EditComplete,
        IdeCommandRegistry.EditToggleComment,
        IdeCommandRegistry.EditFormat
    ];

    public static IReadOnlyList<EditorContextMenuGroup> Build(
        IdeCommandRegistry registry,
        IdeCommandContext context,
        EditorNativeEditAvailability native,
        bool includeSourceCommands = true,
        bool hasSymbolTarget = false,
        EditorContextRunAvailability? runAvailability = null)
    {
        var platform = context.ResolvePlatform();
        var primary = new List<EditorContextMenuItem>
        {
            Native("撤销", EditorContextMenuCommand.Undo, !context.ActiveDocumentIsReadOnly && native.CanUndo,
                context.ActiveDocumentIsReadOnly ? "只读文档不可编辑" : "没有可撤销的编辑", Chord("Z", platform)),
            Native("重做", EditorContextMenuCommand.Redo, !context.ActiveDocumentIsReadOnly && native.CanRedo,
                context.ActiveDocumentIsReadOnly ? "只读文档不可编辑" : "没有可重做的编辑",
                platform == IdePlatform.MacOs ? "Shift+Cmd+Z" : "Ctrl+Y"),
            Native("剪切", EditorContextMenuCommand.Cut, !context.ActiveDocumentIsReadOnly && native.CanCut,
                context.ActiveDocumentIsReadOnly ? "只读文档不可剪切" : "没有选中的可剪切文本", Chord("X", platform)),
            Native("复制", EditorContextMenuCommand.Copy, native.CanCopy,
                "没有选中的可复制文本", Chord("C", platform)),
            Native("粘贴", EditorContextMenuCommand.Paste, !context.ActiveDocumentIsReadOnly && native.CanPaste,
                context.ActiveDocumentIsReadOnly ? "只读文档不可粘贴" : "剪贴板中没有可粘贴的文本", Chord("V", platform)),
            Native("删除", EditorContextMenuCommand.Delete, !context.ActiveDocumentIsReadOnly && native.CanDelete,
                context.ActiveDocumentIsReadOnly ? "只读文档不可删除" : "没有可删除的选中内容", null),
            Native("全选", EditorContextMenuCommand.SelectAll, native.CanSelectAll,
                "当前没有可选内容", Chord("A", platform))
        };

        var groups = new List<EditorContextMenuGroup>();
        if (includeSourceCommands && hasSymbolTarget && context.ActiveDocumentIsOld8)
        {
            var semantic = new List<EditorContextMenuItem>();
            AddRegistryItem(
                semantic,
                registry,
                context,
                IdeCommandRegistry.EditGoToDefinition,
                EditorContextMenuCommand.GoToDefinition);
            AddRegistryItem(
                semantic,
                registry,
                context,
                IdeCommandRegistry.EditFindReferences,
                EditorContextMenuCommand.FindReferences);
            AddRegistryItem(
                semantic,
                registry,
                context,
                IdeCommandRegistry.EditRename,
                EditorContextMenuCommand.RenameSymbol,
                context.ActiveDocumentIsReadOnly ? "只读文档不可重命名" : null);
            var canDocument = context.ActiveDocumentIsOld8 && context.IsLspRunning;
            var documentReason = !context.ActiveDocumentIsOld8
                ? "快速文档仅支持 .old8 源码文档"
                : !context.IsLspRunning ? "LSP 未连接" : null;
            semantic.Add(new EditorContextMenuItem(
                "快速文档",
                EditorContextMenuCommand.ShowQuickDocumentation,
                canDocument,
                documentReason));
            if (semantic.Count > 0)
            {
                groups.Add(new EditorContextMenuGroup(semantic));
            }
        }

        if (includeSourceCommands &&
            runAvailability is not null &&
            context.ActiveDocumentIsOld8 &&
            !context.ActiveDocumentIsFormMode)
        {
            var runItems = new List<EditorContextMenuItem>();
            if (runAvailability.HasSelection)
            {
                var descriptor = registry.Find(IdeCommandRegistry.SessionRunSelection);
                if (descriptor is not null)
                {
                    var availability = registry.Evaluate(IdeCommandRegistry.SessionRunSelection, context);
                    runItems.Add(new EditorContextMenuItem(
                        "在解释会话中运行选区",
                        EditorContextMenuCommand.RunSelectionInSession,
                        availability.CanExecute,
                        availability.DisabledReason));
                }
            }

            if (runAvailability.HasExistingFile)
            {
                var run = registry.Evaluate(IdeCommandRegistry.RunStart, context);
                runItems.Add(new EditorContextMenuItem(
                    "运行当前文件",
                    EditorContextMenuCommand.RunCurrentFile,
                    run.CanExecute,
                    run.DisabledReason));
                var debug = registry.Evaluate(IdeCommandRegistry.DebugStart, context);
                runItems.Add(new EditorContextMenuItem(
                    "调试当前文件",
                    EditorContextMenuCommand.DebugCurrentFile,
                    debug.CanExecute,
                    debug.DisabledReason));
            }

            if (runItems.Count > 0)
            {
                groups.Add(new EditorContextMenuGroup(runItems));
            }
        }

        groups.Add(new EditorContextMenuGroup(primary));
        if (!includeSourceCommands)
        {
            return groups;
        }

        var source = new List<EditorContextMenuItem>();
        foreach (var commandId in SourceCommandIds)
        {
            var descriptor = registry.Find(commandId);
            if (descriptor is null)
            {
                continue;
            }

            var availability = registry.Evaluate(commandId, context);
            source.Add(new EditorContextMenuItem(
                descriptor.Title,
                EditorContextMenuCommand.RunRegisteredCommand,
                availability.CanExecute,
                availability.DisabledReason,
                registry.GetShortcutHint(commandId, context),
                commandId));
        }

        if (source.Count > 0)
        {
            groups.Add(new EditorContextMenuGroup(source));
        }

        return groups;
    }

    private static void AddRegistryItem(
        List<EditorContextMenuItem> items,
        IdeCommandRegistry registry,
        IdeCommandContext context,
        string commandId,
        EditorContextMenuCommand command,
        string? unavailableReason = null)
    {
        var descriptor = registry.Find(commandId);
        if (descriptor is null)
        {
            return;
        }

        var availability = registry.Evaluate(commandId, context);
        var reason = unavailableReason ?? availability.DisabledReason;
        items.Add(new EditorContextMenuItem(
            descriptor.Title,
            command,
            availability.CanExecute && unavailableReason is null,
            reason,
            registry.GetShortcutHint(commandId, context),
            commandId));
    }

    private static EditorContextMenuItem Native(
        string header,
        EditorContextMenuCommand command,
        bool canExecute,
        string disabledReason,
        string? shortcut)
    {
        return new EditorContextMenuItem(
            header,
            command,
            canExecute,
            canExecute ? null : disabledReason,
            shortcut);
    }

    private static string Chord(string key, IdePlatform platform) =>
        platform == IdePlatform.MacOs ? $"Cmd+{key}" : $"Ctrl+{key}";
}

/// <summary>右键位置若落在标识符字符上才提供语义操作；空白与行尾不猜测最近符号。</summary>
public static class EditorContextSymbolTarget
{
    public static bool TryGetIdentifierRange(
        string text,
        int offset,
        out int start,
        out int length)
    {
        start = 0;
        length = 0;
        if (string.IsNullOrEmpty(text) ||
            offset < 0 ||
            offset >= text.Length ||
            !Old8EditContext.IsIdentifierPart(text[offset]))
        {
            return false;
        }

        start = offset;
        while (start > 0 && Old8EditContext.IsIdentifierPart(text[start - 1]))
        {
            start--;
        }

        var end = offset + 1;
        while (end < text.Length && Old8EditContext.IsIdentifierPart(text[end]))
        {
            end++;
        }

        length = end - start;
        return true;
    }
}
