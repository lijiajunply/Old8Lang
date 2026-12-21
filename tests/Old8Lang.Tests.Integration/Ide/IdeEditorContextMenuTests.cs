using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeEditorContextMenuTests
{
    [Fact]
    public void RightClickInsideSelectionPreservesBothDirections()
    {
        var forward = EditorContextSelectionResolver.ResolveRightClick(5, 2, 9, true, 20);
        var reverse = EditorContextSelectionResolver.ResolveRightClick(5, 9, 2, true, 20);

        Assert.Equal(new EditorContextSelection(2, 9, true), forward);
        Assert.Equal(new EditorContextSelection(9, 2, true), reverse);
        Assert.Equal(new EditorContextSelection(2, 9, true),
            EditorContextSelectionResolver.ResolveRightClick(2, 2, 9, true, 20));
    }

    [Theory]
    [InlineData(9)]
    [InlineData(0)]
    [InlineData(12)]
    public void RightClickOutsideSelectionMovesCaretAndClearsSelection(int offset)
    {
        Assert.Equal(new EditorContextSelection(offset, offset, false),
            EditorContextSelectionResolver.ResolveRightClick(offset, 2, 9, true, 20));
    }

    [Fact]
    public void LineTailAndEmptySelectionStayCollapsedWithoutSelectingASymbol()
    {
        Assert.Equal(new EditorContextSelection(11, 11, false),
            EditorContextSelectionResolver.ResolveRightClick(11, 2, 9, true, 11));
        Assert.Equal(new EditorContextSelection(7, 7, false),
            EditorContextSelectionResolver.ResolveRightClick(7, 2, 2, false, 11));
        Assert.Equal(new EditorContextSelection(11, 11, false),
            EditorContextSelectionResolver.ResolveRightClick(99, 2, 2, false, 11));
    }

    [Fact]
    public void SymbolTargetOnlyRecognizesIdentifierCharacters()
    {
        Assert.True(EditorContextSymbolTarget.TryGetIdentifierRange("value <- userName", 15, out var start, out var length));
        Assert.Equal(9, start);
        Assert.Equal(8, length);
        Assert.False(EditorContextSymbolTarget.TryGetIdentifierRange("value <- userName", 8, out _, out _));
        Assert.False(EditorContextSymbolTarget.TryGetIdentifierRange("value <- userName", 17, out _, out _));
        Assert.False(EditorContextSymbolTarget.TryGetIdentifierRange("value <- userName", -1, out _, out _));
    }

    [Fact]
    public void ReadOnlyDocumentKeepsCopyAndSelectAllWhileExplainingDisabledEdits()
    {
        var registry = IdeCommandRegistry.CreateDefault();
        var context = new IdeCommandContext
        {
            HasActiveDocument = true,
            ActiveDocumentIsOld8 = true,
            ActiveDocumentIsReadOnly = true,
            IsLspRunning = false,
            IsMacOs = true
        };
        var native = new EditorNativeEditAvailability(
            CanUndo: false,
            CanRedo: false,
            CanCut: false,
            CanCopy: true,
            CanPaste: false,
            CanDelete: false,
            CanSelectAll: true);

        var groups = EditorContextMenuModel.Build(registry, context, native);

        Assert.Equal(2, groups.Count);
        Assert.Equal(
            ["撤销", "重做", "剪切", "复制", "粘贴", "删除", "全选"],
            groups[0].Items.Select(item => item.Header));
        Assert.True(groups[0].Items.Single(item => item.Command == EditorContextMenuCommand.Copy).CanExecute);
        Assert.True(groups[0].Items.Single(item => item.Command == EditorContextMenuCommand.SelectAll).CanExecute);
        Assert.All(
            groups[0].Items.Where(item => item.Command is not (EditorContextMenuCommand.Copy or EditorContextMenuCommand.SelectAll)),
            item =>
            {
                Assert.False(item.CanExecute);
                Assert.False(string.IsNullOrWhiteSpace(item.DisabledReason));
            });
        Assert.Contains("只读", groups[0].Items.Single(item => item.Command == EditorContextMenuCommand.Cut).DisabledReason);
        Assert.Equal("Cmd+C", groups[0].Items.Single(item => item.Command == EditorContextMenuCommand.Copy).ShortcutHint);
        Assert.Equal("Shift+Cmd+Z", groups[0].Items.Single(item => item.Command == EditorContextMenuCommand.Redo).ShortcutHint);
    }

    [Fact]
    public void SourceCommandsUseRegistryAvailabilityShortcutsAndReasons()
    {
        var registry = IdeCommandRegistry.CreateDefault();
        var context = new IdeCommandContext
        {
            HasActiveDocument = true,
            ActiveDocumentIsOld8 = true,
            IsLspRunning = false,
            IsMacOs = false
        };
        var native = new EditorNativeEditAvailability(false, false, false, false, false, false, true);

        var source = EditorContextMenuModel.Build(registry, context, native)[1].Items;

        Assert.Equal(
            [IdeCommandRegistry.EditComplete, IdeCommandRegistry.EditToggleComment, IdeCommandRegistry.EditFormat],
            source.Select(item => item.CommandId));
        var format = source.Single(item => item.CommandId == IdeCommandRegistry.EditFormat);
        Assert.False(format.CanExecute);
        Assert.Contains("LSP", format.DisabledReason);
        Assert.True(source.Single(item => item.CommandId == IdeCommandRegistry.EditComplete).CanExecute);
        Assert.DoesNotContain(
            EditorContextMenuModel.Build(registry, context, native, includeSourceCommands: false)
                .SelectMany(group => group.Items),
            item => item.CommandId is not null);
    }

    [Fact]
    public void SymbolTargetAddsSemanticGroupBeforeBaseEditingAndRenameRespectsReadOnly()
    {
        var registry = IdeCommandRegistry.CreateDefault();
        var context = new IdeCommandContext
        {
            HasActiveDocument = true,
            ActiveDocumentIsOld8 = true,
            IsLspRunning = true,
            IsMacOs = true
        };
        var native = new EditorNativeEditAvailability(true, true, true, true, true, true, true);

        var groups = EditorContextMenuModel.Build(registry, context, native, hasSymbolTarget: true);

        Assert.Equal(
            [
                EditorContextMenuCommand.GoToDefinition,
                EditorContextMenuCommand.FindReferences,
                EditorContextMenuCommand.RenameSymbol,
                EditorContextMenuCommand.ShowQuickDocumentation
            ],
            groups[0].Items.Select(item => item.Command));
        Assert.Equal("F12", groups[0].Items[0].ShortcutHint);
        Assert.True(groups[0].Items[^1].CanExecute);

        var readOnlyGroups = EditorContextMenuModel.Build(
            registry,
            context with { ActiveDocumentIsReadOnly = true },
            native,
            hasSymbolTarget: true);
        var rename = readOnlyGroups[0].Items.Single(item => item.Command == EditorContextMenuCommand.RenameSymbol);
        Assert.False(rename.CanExecute);
        Assert.Contains("只读", rename.DisabledReason);

        var whitespaceGroups = EditorContextMenuModel.Build(registry, context, native, hasSymbolTarget: false);
        Assert.DoesNotContain(
            whitespaceGroups.SelectMany(group => group.Items),
            item => item.Command is EditorContextMenuCommand.GoToDefinition
                or EditorContextMenuCommand.FindReferences
                or EditorContextMenuCommand.RenameSymbol
                or EditorContextMenuCommand.ShowQuickDocumentation);
    }

    [Fact]
    public void RunActionsOnlyAppearForConfirmedSourceTargetsAndExplainDisabledStates()
    {
        var registry = IdeCommandRegistry.CreateDefault();
        var context = new IdeCommandContext
        {
            HasActiveDocument = true,
            ActiveDocumentIsOld8 = true,
            ActiveDocumentIsReadOnly = false,
            IsLspRunning = true,
            IsMacOs = true
        };
        var native = new EditorNativeEditAvailability(true, true, true, true, true, true, true);

        var withSelectionAndFile = EditorContextMenuModel.Build(
            registry,
            context,
            native,
            hasSymbolTarget: true,
            runAvailability: new EditorContextRunAvailability(HasSelection: true, HasExistingFile: true));
        Assert.Equal(
            [
                EditorContextMenuCommand.RunSelectionInSession,
                EditorContextMenuCommand.RunCurrentFile,
                EditorContextMenuCommand.DebugCurrentFile
            ],
            withSelectionAndFile[1].Items.Select(item => item.Command));
        Assert.All(withSelectionAndFile[1].Items, item => Assert.True(item.CanExecute));

        var noSelectionNoFile = EditorContextMenuModel.Build(
            registry,
            context,
            native,
            runAvailability: new EditorContextRunAvailability(HasSelection: false, HasExistingFile: false));
        Assert.DoesNotContain(
            noSelectionNoFile.SelectMany(group => group.Items),
            item => item.Command is EditorContextMenuCommand.RunSelectionInSession
                or EditorContextMenuCommand.RunCurrentFile
                or EditorContextMenuCommand.DebugCurrentFile);

        var running = context with { IsRunning = true, IsDebugging = true, IsIlMode = true };
        var disabled = EditorContextMenuModel.Build(
            registry,
            running,
            native,
            runAvailability: new EditorContextRunAvailability(HasSelection: false, HasExistingFile: true));
        var items = disabled.SelectMany(group => group.Items).ToArray();
        Assert.Contains("运行", items.Single(item => item.Command == EditorContextMenuCommand.RunCurrentFile).DisabledReason);
        var debug = items.Single(item => item.Command == EditorContextMenuCommand.DebugCurrentFile);
        Assert.False(debug.CanExecute);
        Assert.False(string.IsNullOrWhiteSpace(debug.DisabledReason));

        var nonSource = EditorContextMenuModel.Build(
            registry,
            context with { ActiveDocumentIsOld8 = false },
            native,
            runAvailability: new EditorContextRunAvailability(HasSelection: true, HasExistingFile: true));
        Assert.DoesNotContain(
            nonSource.SelectMany(group => group.Items),
            item => item.Command is EditorContextMenuCommand.RunSelectionInSession
                or EditorContextMenuCommand.RunCurrentFile
                or EditorContextMenuCommand.DebugCurrentFile);
    }

    [Fact]
    public void OfflineSymbolTargetKeepsSemanticGroupWithLspReasons()
    {
        var registry = IdeCommandRegistry.CreateDefault();
        var context = new IdeCommandContext
        {
            HasActiveDocument = true,
            ActiveDocumentIsOld8 = true,
            IsLspRunning = false,
            IsMacOs = false
        };
        var native = new EditorNativeEditAvailability(false, false, false, false, false, false, true);

        var groups = EditorContextMenuModel.Build(registry, context, native, hasSymbolTarget: true);
        var semantic = groups[0].Items;

        Assert.Equal(
            [
                EditorContextMenuCommand.GoToDefinition,
                EditorContextMenuCommand.FindReferences,
                EditorContextMenuCommand.RenameSymbol,
                EditorContextMenuCommand.ShowQuickDocumentation
            ],
            semantic.Select(item => item.Command));
        Assert.All(semantic, item =>
        {
            Assert.False(item.CanExecute);
            Assert.Contains("LSP", item.DisabledReason);
        });
    }

    [Fact]
    public void NonSourceFileKeepsNativeEditingWithoutSemanticOrRunItems()
    {
        var registry = IdeCommandRegistry.CreateDefault();
        var context = new IdeCommandContext
        {
            HasActiveDocument = true,
            ActiveDocumentIsOld8 = false,
            IsLspRunning = true,
            IsMacOs = false
        };
        var native = new EditorNativeEditAvailability(true, false, true, true, false, true, true);

        var groups = EditorContextMenuModel.Build(
            registry,
            context,
            native,
            includeSourceCommands: false,
            hasSymbolTarget: true,
            runAvailability: new EditorContextRunAvailability(HasSelection: true, HasExistingFile: true));
        var items = groups.SelectMany(group => group.Items).ToArray();

        Assert.Single(groups);
        Assert.Contains(items, item => item.Command == EditorContextMenuCommand.Copy && item.CanExecute);
        Assert.DoesNotContain(items, item =>
            item.Command is EditorContextMenuCommand.GoToDefinition
                or EditorContextMenuCommand.FindReferences
                or EditorContextMenuCommand.RenameSymbol
                or EditorContextMenuCommand.ShowQuickDocumentation
                or EditorContextMenuCommand.RunSelectionInSession
                or EditorContextMenuCommand.RunCurrentFile
                or EditorContextMenuCommand.DebugCurrentFile);
    }
}
