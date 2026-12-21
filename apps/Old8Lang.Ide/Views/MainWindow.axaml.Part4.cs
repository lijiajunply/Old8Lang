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
    private static readonly Dictionary<string, KeyGesture?> ShortcutGestureCache = new(StringComparer.Ordinal);

    private static void ApplyEditorContextMenuShortcut(MenuItem menuItem, string? hint)
    {
        if (string.IsNullOrWhiteSpace(hint))
        {
            return;
        }

        if (!ShortcutGestureCache.TryGetValue(hint, out var gesture))
        {
            try
            {
                gesture = KeyGesture.Parse(hint);
            }
            catch (Exception)
            {
                gesture = null;
            }

            ShortcutGestureCache[hint] = gesture;
        }

        if (gesture is not null)
        {
            menuItem.InputGesture = gesture;
        }
        else
        {
            menuItem.Header = $"{menuItem.Header}    {hint}";
        }
    }

    private async Task ExecuteEditorContextMenuCommandAsync(
        EditorContextMenuItem item,
        int targetOffset,
        TextDocument contextDocument,
        object contextVersion)
    {
        if (item.Command is EditorContextMenuCommand.GoToDefinition
                or EditorContextMenuCommand.FindReferences
                or EditorContextMenuCommand.RenameSymbol
                or EditorContextMenuCommand.ShowQuickDocumentation
                or EditorContextMenuCommand.RunSelectionInSession
                or EditorContextMenuCommand.RunCurrentFile
                or EditorContextMenuCommand.DebugCurrentFile &&
            (!ReferenceEquals(CodeEditor.Document, contextDocument) ||
             !Equals(contextDocument.Version, contextVersion)))
        {
            if (_vm is not null)
            {
                _vm.StatusBarMessage = "文档已变化，请重新打开右键菜单。";
            }

            return;
        }

        switch (item.Command)
        {
            case EditorContextMenuCommand.Undo:
                CodeEditor.Undo();
                break;
            case EditorContextMenuCommand.Redo:
                CodeEditor.Redo();
                break;
            case EditorContextMenuCommand.Cut:
                CodeEditor.Cut();
                break;
            case EditorContextMenuCommand.Copy:
                CodeEditor.Copy();
                break;
            case EditorContextMenuCommand.Paste:
                CodeEditor.Paste();
                break;
            case EditorContextMenuCommand.Delete:
                CodeEditor.Delete();
                break;
            case EditorContextMenuCommand.SelectAll:
                CodeEditor.SelectAll();
                break;
            case EditorContextMenuCommand.RunRegisteredCommand:
                if (_vm is not null && !string.IsNullOrWhiteSpace(item.CommandId))
                {
                    await _vm.ExecuteCommandAsync(item.CommandId);
                }

                break;
            case EditorContextMenuCommand.GoToDefinition:
            case EditorContextMenuCommand.FindReferences:
            case EditorContextMenuCommand.RenameSymbol:
                if (_vm?.ActiveTab is not { IsOld8File: true } tab ||
                    !ReferenceEquals(contextDocument, tab.Document))
                {
                    break;
                }

                var offset = ClampDocumentOffset(contextDocument, targetOffset);
                var location = contextDocument.GetLocation(offset);
                if (item.Command == EditorContextMenuCommand.GoToDefinition)
                {
                    await _vm.GoToDefinitionAsync(Math.Max(0, location.Line - 1), Math.Max(0, location.Column - 1));
                }
                else if (item.Command == EditorContextMenuCommand.FindReferences)
                {
                    await _vm.FindReferencesAsync(Math.Max(0, location.Line - 1), Math.Max(0, location.Column - 1));
                }
                else
                {
                    await RenameSymbolAtOffsetAsync(offset);
                }

                break;
            case EditorContextMenuCommand.ShowQuickDocumentation:
                await ShowQuickDocumentationAtOffsetAsync(targetOffset, contextDocument, contextVersion);
                break;
            case EditorContextMenuCommand.RunSelectionInSession:
                if (_vm?.ActiveTab is not { IsOld8File: true, IsFormMode: false } runTab ||
                    !ReferenceEquals(runTab.Document, contextDocument) ||
                    CodeEditor.TextArea.Selection.IsEmpty)
                {
                    break;
                }

                FocusCodeEditorCore();
                _vm.RunSelectionInSession();
                return;
            case EditorContextMenuCommand.RunCurrentFile:
                if (_vm?.ActiveTab is not { IsOld8File: true, IsFormMode: false } fileRunTab ||
                    !ReferenceEquals(fileRunTab.Document, contextDocument) ||
                    !File.Exists(fileRunTab.FilePath))
                {
                    break;
                }

                FocusCodeEditorCore();
                await _vm.RunFileAsync(fileRunTab.FilePath);
                return;
            case EditorContextMenuCommand.DebugCurrentFile:
                if (_vm?.ActiveTab is not { IsOld8File: true, IsFormMode: false } fileDebugTab ||
                    !ReferenceEquals(fileDebugTab.Document, contextDocument) ||
                    !File.Exists(fileDebugTab.FilePath))
                {
                    break;
                }

                FocusCodeEditorCore();
                await _vm.DebugFileAsync(fileDebugTab.FilePath);
                return;
        }

        FocusCodeEditorCore();
    }

    private async Task ShowQuickDocumentationAtOffsetAsync(
        int targetOffset,
        TextDocument contextDocument,
        object contextVersion)
    {
        if (_vm?.ActiveTab is not { IsOld8File: true } tab ||
            !ReferenceEquals(CodeEditor.Document, contextDocument) ||
            !Equals(contextDocument.Version, contextVersion))
        {
            return;
        }

        var offset = ClampDocumentOffset(contextDocument, targetOffset);
        var location = contextDocument.GetLocation(offset);
        var hover = await _vm.RequestHoverAsync(
            Math.Max(0, location.Line - 1),
            Math.Max(0, location.Column - 1));
        if (_vm.ActiveTab != tab ||
            !ReferenceEquals(CodeEditor.Document, contextDocument) ||
            !Equals(contextDocument.Version, contextVersion))
        {
            return;
        }

        if (hover is null || string.IsNullOrWhiteSpace(hover.MarkdownContent))
        {
            _vm.StatusBarMessage = "当前位置没有可用的快速文档";
            return;
        }

        _hoverLine = location.Line;
        _hoverColumn = location.Column;
        var lineText = location.Line >= 1 && location.Line <= contextDocument.LineCount
            ? contextDocument.GetText(contextDocument.GetLineByNumber(location.Line))
            : null;
        _activeHoverRange = EditorHoverHelper.ResolveEffectiveRange(
            hover.Range,
            lineText,
            location.Line - 1,
            location.Column - 1);
        ShowHoverPopup(hover.MarkdownContent, location.Line, location.Column);
    }

    private async Task OpenDocumentLinkAsync(string target)
    {
        try
        {
            if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                if (_vm is not null && File.Exists(uri.LocalPath))
                {
                    await _vm.OpenFileAsync(uri.LocalPath);
                    return;
                }
            }

            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            if (_vm is not null) _vm.StatusBarMessage = $"无法打开链接：{ex.Message}";
        }
    }

    private void ScheduleDecorationRefresh()
    {
        if (_vm?.ActiveTab is not { IsOld8File: true } || !_vm.LspCapabilities.HasAny) return;
        _decorationRefreshTimer.Stop();
        _decorationRefreshTimer.Start();
    }

    private void OnDecorationRefreshTimerTick(object? sender, EventArgs e)
    {
        _decorationRefreshTimer.Stop();
        if (_vm?.ActiveTab is not { IsOld8File: true } tab) return;
        var range = GetVisibleRange();
        _ = _vm.RefreshDocumentDecorationsAsync(tab, range);
    }

    private VisibleRange? GetVisibleRange()
    {
        if (CodeEditor.Document is not { } document) return null;
        var textView = CodeEditor.TextArea.TextView;
        if (!textView.VisualLinesValid || textView.VisualLines.Count == 0) return null;
        var first = textView.VisualLines[0].FirstDocumentLine.LineNumber - 1;
        var last = textView.VisualLines[^1].LastDocumentLine.LineNumber - 1;
        return LspVisibleRange.FromViewport(first, last, document.LineCount);
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        HideHover();
        if (_suppressTextChanged || _vm?.ActiveTab is null) return;
        _vm.OnActiveDocumentTextChanged(_vm.ActiveTab);
    }

    private void OnSnippetPlaceholderDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        if (_snippetPlaceholderSession is null ||
            !ReferenceEquals(sender, _snippetPlaceholderDocument))
        {
            return;
        }

        if (!_snippetPlaceholderSession.OnDocumentChanged(
                e.Offset,
                e.RemovalLength,
                e.InsertionLength))
        {
            _snippetPlaceholderSession = null;
        }
    }

    private void BeginSnippetPlaceholderSession(SnippetExpander.Result expansion, int offset)
    {
        _snippetPlaceholderSession = SnippetPlaceholderSession.FromExpansion(
            expansion,
            offset,
            offset + expansion.CaretOffset);
        if (_snippetPlaceholderSession is not null &&
            _snippetPlaceholderSession.TryGetCurrentRange(out var start, out var length))
        {
            CodeEditor.Select(start, length);
        }
    }

    private async void OnEditorTextEntered(object? sender, TextInputEventArgs e)
    {
        if (_vm?.ActiveTab is null || string.IsNullOrEmpty(e.Text)) return;

        // 自动闭合的右符号已在光标后时，输入同字符只越过它，不再插入第二个。
        var skipAutoClose = false;
        if (e.Text.Length == 1 &&
            EditPairingRules.IsClosingCharacter(e.Text[0]) &&
            CodeEditor.Document is { } pairedDocument &&
            CodeEditor.CaretOffset > 0 &&
            CodeEditor.CaretOffset < pairedDocument.TextLength &&
            pairedDocument.GetCharAt(CodeEditor.CaretOffset) == e.Text[0] &&
            pairedDocument.GetCharAt(CodeEditor.CaretOffset - 1) == e.Text[0])
        {
            pairedDocument.Remove(CodeEditor.CaretOffset, 1);
            skipAutoClose = true;
        }

        // 自动闭合括号与引号 (E01)
        var closing = !skipAutoClose && e.Text.Length == 1
            ? EditPairingRules.GetAutoClosingCharacter(e.Text[0])
            : null;
        if (closing is not null)
        {
            var offset = CodeEditor.CaretOffset;
            CodeEditor.Document.Insert(offset, closing.Value.ToString());
            CodeEditor.CaretOffset = offset;
        }

        if (e.Text is "(" or "," or ")" && _vm.ActiveTab.IsOld8File)
        {
            var loc = CodeEditor.Document.GetLocation(CodeEditor.CaretOffset);
            if (e.Text is "(" or ",")
            {
                _ = _vm.UpdateHoverAsync(loc.Line - 1, loc.Column - 1);
            }

            await UpdateSignatureHelpAsync(loc.Line - 1, loc.Column - 1);
            return;
        }

        if (_vm.ActiveTab.IsJson)
        {
            if (!_vm.ActiveTab.IsReadOnly &&
                (e.Text == "\"" || (e.Text.Length == 1 && (char.IsLetterOrDigit(e.Text[0]) || e.Text[0] is '_' or '-'))))
            {
                RestartCompletionTimer();
            }

            return;
        }

        if (!_vm.ActiveTab.IsOld8File || _vm.ActiveTab.IsReadOnly) return;

        if (e.Text == ".")
        {
            if (_snippetPlaceholderSession is { IsActive: true })
            {
                return;
            }

            if (CodeEditor.Document is { } document &&
                (Old8EditContext.IsDecimalPoint(document.Text, CodeEditor.CaretOffset) ||
                 Old8EditContext.IsInCommentOrString(document.Text, CodeEditor.CaretOffset)))
            {
                return;
            }

            _completionTimer.Stop();
            await ShowCompletionAsync(includeSnippets: false, triggerKind: 2, triggerCharacter: ".");
            return;
        }

        if (e.Text.All(Old8EditContext.IsIdentifierPart))
        {
            RestartCompletionTimer();
        }
    }

    private void RestartCompletionTimer()
    {
        if (_snippetPlaceholderSession is { IsActive: true })
        {
            return;
        }

        _completionTimer.Stop();
        _completionTimer.Start();
    }

    private async Task UpdateSignatureHelpAsync(int line, int character)
    {
        if (_vm?.ActiveTab is not { IsOld8File: true } tab || CodeEditor.Document is not { } document)
        {
            return;
        }

        _signatureRefreshTimer.Stop();
        _signatureCts?.Cancel();
        var cts = new CancellationTokenSource();
        _signatureCts = cts;
        var requestId = ++_signatureRequestId;
        var tabVersion = tab.DocumentVersion;
        var documentVersion = document.Version;
        try
        {
            var result = await _vm.RequestSignatureHelpAsync(line, character, cts.Token);
            if (cts.IsCancellationRequested ||
                requestId != _signatureRequestId ||
                _vm.ActiveTab != tab ||
                tab.DocumentVersion != tabVersion ||
                !ReferenceEquals(CodeEditor.Document, document) ||
                !Equals(document.Version, documentVersion))
            {
                return;
            }

            _vm.ApplySignatureHelp(result);
            UpdateSignatureBarPlacement();
        }
        catch (OperationCanceledException __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }
        finally
        {
            if (ReferenceEquals(_signatureCts, cts))
            {
                _signatureCts = null;
            }
        }
    }

    private void CancelSignatureHelp()
    {
        _signatureRefreshTimer.Stop();
        _signatureCts?.Cancel();
        _signatureCts = null;
        _signatureRequestId++;
        if (_vm is not null)
        {
            _vm.ClearSignatureHelp();
        }
    }

    private void ScheduleSignatureHelpRefresh()
    {
        _signatureRefreshTimer.Stop();
        _signatureRefreshTimer.Start();
    }

    private async void OnSignatureRefreshTimerTick(object? sender, EventArgs e)
    {
        _signatureRefreshTimer.Stop();
        if (_vm?.ActiveTab is not { IsOld8File: true } || CodeEditor.Document is null)
        {
            return;
        }

        var caret = CodeEditor.TextArea.Caret.Location;
        await UpdateSignatureHelpAsync(Math.Max(0, caret.Line - 1), Math.Max(0, caret.Column - 1));
    }

} 
