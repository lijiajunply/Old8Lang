using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using AvaloniaEdit.TextMate;
using IconPacks.Avalonia.Codicons;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Sessions;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Editor;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;
using TextMateSharp.Grammars;

namespace Old8Lang.Ide.Views;

partial class MainWindow
{
    private async void OnContextActionsRequested()
    {
        if (_vm is null || _vm.ActiveTab is not { IsOld8File: true } || CodeEditor.Document is not { } document)
        {
            _vm?.OpenContextActions();
            return;
        }

        var (anchor, active, hasSelection) = CaptureSelection();
        var start = hasSelection ? Math.Min(anchor, active) : CodeEditor.CaretOffset;
        var end = hasSelection ? Math.Max(anchor, active) : CodeEditor.CaretOffset;
        var startLine = document.GetLineByOffset(start);
        var endLine = document.GetLineByOffset(end);
        var range = new LspRange(
            new LspPosition(startLine.LineNumber - 1, start - startLine.Offset),
            new LspPosition(endLine.LineNumber - 1, end - endLine.Offset));
        await ShowCodeActionsAsync(range);
    }

    private async Task ShowCodeActionsAsync(LspRange range, bool fixesOnly = false)
    {
        if (_vm is null || _vm.ActiveTab is not { IsOld8File: true } tab || CodeEditor.Document is not { } document) return;
        if (!_vm.IsLspRequestAvailable)
        {
            _vm.StatusBarMessage = CodeActionMenuBuilder.DescribeEmptyState(lspAvailable: false, stillChecking: false);
            return;
        }

        var version = tab.DocumentVersion;
        var requestRange = fixesOnly ? range : CaptureLspSelectionRange();
        IReadOnlyList<string>? only = fixesOnly ? ["quickfix"] : null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            _vm.StatusBarMessage = "正在获取代码操作…";
            var actions = await _vm.RequestCodeActionsAsync(requestRange, only: only);
            if (_vm.ActiveTab != tab || tab.DocumentVersion != version || CodeEditor.Document != document)
            {
                return;
            }

            if (!fixesOnly)
            {
                var liveRange = CaptureLspSelectionRange();
                if (!RangesEqual(liveRange, requestRange))
                {
                    requestRange = liveRange;
                    continue;
                }
            }

            if (fixesOnly)
            {
                actions = actions.Where(action => action.Kind == "quickfix").ToArray();
            }

            if (actions.Count == 0)
            {
                _vm.StatusBarMessage = CodeActionMenuBuilder.DescribeEmptyState(
                    lspAvailable: true,
                    stillChecking: _vm.IsLspStillChecking);
                return;
            }

            var dialogSelection = CaptureSelection();
            var sentRange = requestRange;
            var chosen = await ShowContextActionsDialogAsync(actions);
            if (chosen is null)
            {
                if (_vm.ActiveTab == tab && tab.DocumentVersion == version && CodeEditor.Document == document)
                {
                    RestoreSelection(dialogSelection.Anchor, dialogSelection.Active, dialogSelection.HasSelection);
                    FocusCodeEditor();
                }

                return;
            }

            if (_vm.ActiveTab != tab || tab.DocumentVersion != version || CodeEditor.Document != document)
            {
                _vm.StatusBarMessage = "文档已变化，已取消应用代码操作。";
                return;
            }

            if (!fixesOnly && !RangesEqual(CaptureLspSelectionRange(), sentRange))
            {
                requestRange = CaptureLspSelectionRange();
                continue;
            }

            if (chosen.IsDisabled)
            {
                _vm.StatusBarMessage = $"代码操作「{chosen.Title}」不可用：{chosen.DisabledReason}";
                return;
            }

            if (chosen.Edit is null)
            {
                _vm.StatusBarMessage = $"代码操作「{chosen.Title}」没有可应用的编辑或已注册的命令执行入口。";
                return;
            }

            await _vm.ApplyWorkspaceEditSafelyAsync(chosen.Edit);
            return;
        }

        _vm.StatusBarMessage = "选区持续变化，已取消代码操作。";
    }

}
