using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AvaloniaEdit.Editing;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.Views;

/// <summary>
/// 主窗口的设置/新建项目浮层生命周期，以及浮层打开前后的焦点与选区快照恢复。
/// </summary>
public partial class MainWindow
{
    private void OnSettingsOverlayOpened()
    {
        if (_vm is null) return;
        ResetShortcutSequence();
        CaptureFocusBeforeOverlay();
        HideHover();
        _completionWindow?.Close();
        SettingsOverlay.FocusSearchInput(AllowPopupTranslation());
    }

    private void OnSettingsOverlayClosed()
    {
        RestoreFocusAfterOverlay();
    }

    private void OnCompletionHistoryClearRequested()
    {
        _completionHistory.Clear();
        if (_vm is not null)
        {
            _vm.StatusBarMessage = "已清除本会话的补全接受历史";
        }
    }

    private void OnNewProjectOverlayOpened()
    {
        if (_vm is null) return;
        ResetShortcutSequence();
        CaptureFocusBeforeOverlay();
        HideHover();
        _completionWindow?.Close();
        NewProjectOverlay.FocusNameInput(AllowPopupTranslation());
    }

    private void OnNewProjectOverlayClosed()
    {
        RestoreFocusAfterOverlay();
    }

    private async void OnBrowseNewProjectParentDirectoryRequested()
    {
        if (_vm is null) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择项目存放目录",
            AllowMultiple = false
        });
        var folder = folders.FirstOrDefault();
        var path = folder?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            _vm.NewProject.SetParentDirectory(path);
        }
    }

    private void CaptureFocusBeforeOverlay()
    {
        if (_vm is null) return;
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        var (anchor, active, hasSelection) = CaptureSelection();
        _savedFocusBeforeOverlay = new FocusSnapshot(
            FocusedElement: focused,
            ActiveTab: _vm.ActiveTab,
            CaretOffset: CodeEditor.CaretOffset,
            SelectionAnchor: anchor,
            SelectionActive: active,
            HasSelection: hasSelection);
    }

    /// <summary>
    /// 捕获选区时保留方向：SimpleSelection 的 StartPosition 是锚点、EndPosition 是活动端（光标端）。
    /// 空选区不能读取 StartPosition/EndPosition（为 (0,0)），直接用光标偏移。
    /// </summary>
    private (int Anchor, int Active, bool HasSelection) CaptureSelection()
    {
        if (CodeEditor.Document is not { } document)
        {
            return (CodeEditor.CaretOffset, CodeEditor.CaretOffset, false);
        }

        var selection = CodeEditor.TextArea.Selection;
        if (selection.IsEmpty)
        {
            var caret = ClampDocumentOffset(document, CodeEditor.CaretOffset);
            return (caret, caret, false);
        }

        var anchor = ClampDocumentOffset(document, document.GetOffset(selection.StartPosition.Location));
        var active = ClampDocumentOffset(document, document.GetOffset(selection.EndPosition.Location));
        return (anchor, active, true);
    }

    private void RestoreSelection(int anchor, int active, bool hasSelection)
    {
        if (CodeEditor.Document is not { } document) return;
        var newAnchor = ClampDocumentOffset(document, anchor);
        var newActive = ClampDocumentOffset(document, active);
        if (!hasSelection || newAnchor == newActive)
        {
            CodeEditor.TextArea.ClearSelection();
            CodeEditor.TextArea.Caret.Offset = newActive;
            return;
        }

        // Selection.Create 不排序：传入 (锚点, 活动端) 保留选区方向；光标放到活动端，避免异步选区校验清空选区。
        CodeEditor.TextArea.Selection = Selection.Create(CodeEditor.TextArea, newAnchor, newActive);
        CodeEditor.TextArea.Caret.Offset = newActive;
    }

    private void RestoreFocusAfterOverlay()
    {
        var snapshot = _savedFocusBeforeOverlay;
        _savedFocusBeforeOverlay = null;
        if (snapshot is null || _vm is null) return;

        Dispatcher.UIThread.Post(() =>
        {
            if (snapshot.ActiveTab is not null && _vm.OpenTabs.Contains(snapshot.ActiveTab))
            {
                _vm.ActiveTab = snapshot.ActiveTab;
            }

            if (CodeEditor.Document is { } doc)
            {
                var max = doc.TextLength;
                CodeEditor.CaretOffset = Math.Clamp(snapshot.CaretOffset, 0, max);
                RestoreSelection(snapshot.SelectionAnchor, snapshot.SelectionActive, snapshot.HasSelection);
            }

            if (snapshot.FocusedElement is Control { IsVisible: true, IsEffectivelyEnabled: true } control)
            {
                TopLevel.GetTopLevel(this)?.FocusManager?.Focus(control);
            }
            else
            {
                FocusCodeEditorCore();
            }
        }, DispatcherPriority.Input);
    }
}
