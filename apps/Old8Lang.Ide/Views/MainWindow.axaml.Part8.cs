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
    private static string CategoryLabel(SignatureImpactCategory category) => category switch
    {
        SignatureImpactCategory.Declaration => "声明",
        SignatureImpactCategory.DirectCall => "直接调用",
        SignatureImpactCategory.UncertainCandidate => "无法确认",
        _ => "不可写"
    };

    private async void OnRunSelectionInSessionRequested()
    {
        if (_vm is null || CodeEditor.Document is not { } document) return;
        if (_vm.ActiveTab is null || !_vm.ActiveTab.IsOld8File || _vm.ActiveTab.IsFormMode)
        {
            _vm.StatusBarMessage = "请先打开一个 .old8 源码文档，再把选区或当前语句发送到解释会话。";
            return;
        }

        var text = document.Text;
        var (anchor, active, hasSelection) = CaptureSelection();
        SessionSnippet snippet;
        if (hasSelection)
        {
            var start = Math.Min(anchor, active);
            var end = Math.Max(anchor, active);
            if (end <= start)
            {
                _vm.StatusBarMessage = "没有可发送的选中代码。";
                return;
            }

            var selected = text[start..end];
            var startLine = document.GetLineByOffset(start).LineNumber - 1;
            snippet = SessionProtocol.ExtractSelectionStatement(selected, startLine);
        }
        else
        {
            var extracted = SessionProtocol.ExtractStatementAtOffset(text, CodeEditor.CaretOffset);
            if (extracted is null)
            {
                _vm.StatusBarMessage = "光标处没有可发送的语句。";
                return;
            }

            snippet = extracted;
        }

        if (!snippet.Complete)
        {
            _vm.StatusBarMessage = $"当前语句不完整：{snippet.Reason ?? "请补全后再发送，或选择完整代码"}";
            return;
        }

        await _vm.RunSnippetInSessionAsync(snippet.Code, snippet.StartLine);
    }

    private void OnCompleteRequested()
    {
        if (_vm is null) return;
        _ = ShowCompletionAsync(includeSnippets: true, triggerKind: 1);
    }

    private void ShowFindPanel() => OpenInDocumentSearchPanel(replaceMode: false);

    private void ShowReplacePanel() => OpenInDocumentSearchPanel(replaceMode: true);

    /// <summary>当前文档查找/替换复用 AvaloniaEdit 原生 SearchPanel（先核对编辑器原生能力后接入）。</summary>
    private void OpenInDocumentSearchPanel(bool replaceMode)
    {
        if (_vm?.ActiveTab is null || _vm.ActiveTab.IsFormMode) return;
        var panel = CodeEditor.SearchPanel;
        if (panel is null) return;
        panel.IsReplaceMode = replaceMode;
        panel.Open();
        if (!CodeEditor.TextArea.Selection.IsEmpty && !CodeEditor.TextArea.Selection.IsMultiline)
        {
            panel.SearchPattern = CodeEditor.TextArea.Selection.GetText();
        }

        Dispatcher.UIThread.Post(panel.Reactivate, DispatcherPriority.Input);
    }

    private void OnGoToLineRequested() => _ = PromptGoToLineAsync();

    private async Task PromptGoToLineAsync()
    {
        if (_vm is null || CodeEditor.Document is not { } document) return;
        if (_vm.ActiveTab is null || _vm.ActiveTab.IsFormMode) return;
        var lineCount = document.LineCount;
        var targetLine = await ShowGoToLineDialogAsync(CodeEditor.TextArea.Caret.Line, lineCount);
        if (targetLine is not { } line) return;
        var clamped = Math.Clamp(line, 1, lineCount);
        var docLine = document.GetLineByNumber(clamped);
        CodeEditor.CaretOffset = docLine.Offset;
        CodeEditor.ScrollTo(clamped, 1);
        FocusCodeEditorCore();
        _vm.StatusBarMessage = $"已跳转到第 {clamped} 行";
    }

    private async Task<int?> ShowGoToLineDialogAsync(int currentLine, int lineCount)
    {
        var dialog = new Window
        {
            Title = "转到行",
            Width = 360,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };

        var input = new TextBox { Text = currentLine.ToString(), FontSize = 13 };
        var error = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };
        if (Application.Current?.TryFindResource("Status.Error", ActualThemeVariant, out var res) == true &&
            res is IBrush errorBrush)
        {
            error.Foreground = errorBrush;
        }

        var okButton = new Button { Content = "跳转", IsDefault = true, MinWidth = 84 };
        var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };

        void TryAccept()
        {
            var parsed = GoToLineNavigation.Parse(input.Text, lineCount);
            if (parsed.Line is null)
            {
                error.Text = parsed.Error ?? "无效的行号";
                error.IsVisible = true;
                input.Focus();
                input.SelectAll();
                return;
            }

            dialog.Close((int?)parsed.Line.Value);
        }

        okButton.Click += (_, _) => TryAccept();
        cancelButton.Click += (_, _) => dialog.Close((int?)null);
        input.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                TryAccept();
            }
            else if (args.Key == Key.Escape)
            {
                args.Handled = true;
                dialog.Close((int?)null);
            }
        };

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = $"输入要跳转的行号（1–{lineCount}）", TextWrapping = TextWrapping.Wrap },
                input,
                error,
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Children = { okButton, cancelButton }
                }
            }
        };
        dialog.Opened += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
        return await dialog.ShowDialog<int?>(this);
    }

    private void CommentSelectedLines() => ApplyLineCommentOperation(comment: true);

    private void UncommentSelectedLines() => ApplyLineCommentOperation(comment: false);

    /// <summary>
    /// 批量注释/取消注释：保持选区方向，整次操作在同一个撤销组内完成（一次撤销恢复）。
    /// </summary>
    private void ApplyLineCommentOperation(bool comment)
    {
        if (_vm is null || CodeEditor.Document is not { } document || CodeEditor.IsReadOnly) return;
        if (_vm.ActiveTab is null || _vm.ActiveTab.IsFormMode) return;
        var (anchor, active, _) = CaptureSelection();
        var result = comment
            ? LineCommentOperations.Comment(document.Text, anchor, active)
            : LineCommentOperations.Uncomment(document.Text, anchor, active);
        if (!result.Changed) return;

        using (document.RunUpdate())
        {
            document.Text = result.Text;
        }

        var newAnchor = ClampDocumentOffset(document, result.AnchorOffset);
        var newActive = ClampDocumentOffset(document, result.ActiveOffset);
        CodeEditor.TextArea.Selection = Selection.Create(CodeEditor.TextArea, newAnchor, newActive);
        CodeEditor.TextArea.Caret.Offset = newActive;
        FocusCodeEditorCore();
    }

    private static int ClampDocumentOffset(TextDocument document, int offset) =>
        Math.Clamp(offset, 0, document.TextLength);

    private void ToggleLineComment()
    {
        if (CodeEditor.Document is null || CodeEditor.IsReadOnly) return;
        var line = CodeEditor.Document.GetLineByNumber(CodeEditor.TextArea.Caret.Line);
        var text = CodeEditor.Document.GetText(line);
        var trimmed = text.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            var idx = text.IndexOf("//", StringComparison.Ordinal);
            var len = idx + 2 < text.Length && text[idx + 2] == ' ' ? 3 : 2;
            CodeEditor.Document.Remove(line.Offset + idx, len);
        }
        else
        {
            var indent = text.Length - trimmed.Length;
            CodeEditor.Document.Insert(line.Offset + indent, "// ");
        }
    }

    private void OnEditorPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
    {
        if (_ideMargin.Bounds.Width <= 0)
        {
            return;
        }

        var point = e.GetPosition(_ideMargin);
        if (point.X < 0 || point.X >= _ideMargin.Bounds.Width ||
            point.Y < 0 || point.Y >= _ideMargin.Bounds.Height)
        {
            _suppressEditorContextMenu = false;
            return;
        }

        var rightPressed = e.GetCurrentPoint(_ideMargin).Properties.IsRightButtonPressed;
        if (rightPressed)
        {
            _suppressEditorContextMenu = true;
            _editorContextMenu?.Close();
        }
        else
        {
            _suppressEditorContextMenu = false;
        }

        _ideMargin.HandlePointerPressed(e);
    }

    private void OnEditorPointerMovedTunnel(object? sender, PointerEventArgs e)
    {
        if (IsInsideIdeMargin(e))
        {
            _ideMargin.HandlePointerMoved(e);
        }
        else
        {
            _ideMargin.HandlePointerExited();
        }
    }

    private void OnEditorPointerExitedTunnel(object? sender, PointerEventArgs e) =>
        _ideMargin.HandlePointerExited();

    private bool IsInsideIdeMargin(PointerEventArgs e)
    {
        if (_ideMargin.Bounds.Width <= 0)
        {
            return false;
        }

        var point = e.GetPosition(_ideMargin);
        return point.X >= 0 && point.X < _ideMargin.Bounds.Width &&
               point.Y >= 0 && point.Y < _ideMargin.Bounds.Height;
    }

    private void ConfigureMargin()
    {
        _ideMargin.BreakpointLookup = line =>
        {
            if (_vm?.ActiveTab is not { } tab) return null;
            var breakpoint = _vm.Debug.Breakpoints.FirstOrDefault(b =>
                string.Equals(b.FilePath, tab.FilePath, StringComparison.OrdinalIgnoreCase) &&
                b.Line == line);
            return breakpoint is null
                ? null
                : new IdeBreakpointMarker(
                    breakpoint.State,
                    breakpoint.Enabled,
                    breakpoint.StatusMessage,
                    breakpoint.ActualLine,
                    breakpoint.FilePath);
        };

        _ideMargin.CanToggleBreakpoint = _ =>
            _vm is { ActiveTab: { IsOld8File: true, IsReadOnly: false } };

        _ideMargin.BreakpointToggleAsync = async line =>
        {
            if (_vm?.ActiveTab is not { } tab) return;
            await _vm.ToggleBreakpointAsync(tab.FilePath, line);
            _ideMargin.InvalidateVisual();
        };

        _ideMargin.BreakpointEnabledChangedAsync = async (line, enabled) =>
        {
            if (_vm?.ActiveTab is not { } tab) return;
            await _vm.SetBreakpointEnabledAsync(tab.FilePath, line, enabled);
            _ideMargin.InvalidateVisual();
        };
        _ideMargin.ShowBreakpointsRequested = FocusBreakpointsList;

        _ideMargin.ScriptLookup = line =>
            _vm?.ActiveTab is { IsProjectConfig: true }
                ? _vm.ProjectScripts.FirstOrDefault(s => s.KeyLine == line)
                : null;

        _ideMargin.RunScriptAsync = async script =>
        {
            if (_vm is not null)
            {
                await _vm.RunProjectScriptAsync(script);
            }
        };

        _ideMargin.TestLookup = line =>
            _vm?.ActiveTab is { IsOld8File: true } tab
                ? _vm.GetTestsForFileLine(tab.FilePath, line)
                : [];
        _ideMargin.RunTestCaseAsync = async row =>
        {
            if (_vm is null) return;
            await _vm.RunTestCaseAsync(row);
            _ideMargin.InvalidateVisual();
        };
        _ideMargin.DebugTestCaseAsync = async row =>
        {
            if (_vm is null) return;
            await _vm.DebugTestCaseAsync(row);
            _ideMargin.InvalidateVisual();
        };
        _ideMargin.JumpToTestCaseAsync = async row =>
        {
            if (_vm is null) return;
            await _vm.JumpToTestCaseAsync(row);
            _ideMargin.InvalidateVisual();
        };
    }

    private async void OnBreakpointToggleEnabledClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null ||
            sender is not MenuItem { DataContext: BreakpointItemViewModel breakpoint })
        {
            return;
        }

        await _vm.SetBreakpointEnabledAsync(breakpoint.FilePath, breakpoint.Line, !breakpoint.Enabled);
        _ideMargin.InvalidateVisual();
    }

    private async void OnBreakpointRemoveClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null ||
            sender is not MenuItem { DataContext: BreakpointItemViewModel breakpoint })
        {
            return;
        }

        await _vm.RemoveBreakpointAsync(breakpoint.FilePath, breakpoint.Line);
        _ideMargin.InvalidateVisual();
    }

    private async void OnBreakpointAdvancedEditClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null ||
            sender is not MenuItem { DataContext: BreakpointItemViewModel breakpoint })
        {
            return;
        }

        var edit = await ShowBreakpointAdvancedEditDialogAsync(breakpoint, _vm.DebugCapabilities);
        if (edit is null)
        {
            return;
        }

        if (await _vm.ApplyBreakpointAdvancedEditAsync(breakpoint, edit))
        {
            _vm.StatusBarMessage = $"{breakpoint.FileName}:{breakpoint.Line} 断点配置已更新";
        }

        _ideMargin.InvalidateVisual();
    }

    private async Task<BreakpointAdvancedEdit?> ShowBreakpointAdvancedEditDialogAsync(
        BreakpointItemViewModel breakpoint,
        DapCapabilities? capabilities)
    {
        var dialog = new Window
        {
            Title = "编辑断点条件",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };
        var panel = new StackPanel { Margin = new Thickness(18), Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = $"{breakpoint.FileName}:{breakpoint.Line}",
            FontWeight = FontWeight.SemiBold,
            FontSize = 13
        });

        TextBox AddField(string title, string? initial, BreakpointAdvancedField field, string? placeholder)
        {
            var canEdit = BreakpointEditRules.CanEdit(capabilities, field);
            panel.Children.Add(new TextBlock { Text = title, FontSize = 12, Foreground = Brushes.Gray });
            var box = new TextBox
            {
                Text = initial ?? "",
                PlaceholderText = placeholder ?? "",
                IsEnabled = canEdit,
                FontSize = 13
            };
            if (!canEdit)
            {
                ToolTip.SetTip(box, BreakpointEditRules.DisabledReason(capabilities, field));
                panel.Children.Add(new TextBlock
                {
                    Text = BreakpointEditRules.DisabledReason(capabilities, field),
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.Parse("#B07A1F"))
                });
            }

            panel.Children.Add(box);
            return box;
        }

        var conditionBox = AddField("条件表达式", breakpoint.Condition, BreakpointAdvancedField.Condition,
            "留空表示不启用条件（例如 i == 3）");
        var hitBox = AddField("命中次数", breakpoint.HitCondition, BreakpointAdvancedField.HitCondition,
            "留空表示每次命中；支持 5、%2、>=3");
        var logBox = AddField("日志消息", breakpoint.LogMessage, BreakpointAdvancedField.LogMessage,
            "留空表示不启用日志断点");
        var errorText = new TextBlock
        {
            IsVisible = false,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#D64545"))
        };
        panel.Children.Add(errorText);

        var buttons = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8
        };
        var save = new Button { Content = "保存", IsDefault = true, MinWidth = 84 };
        var cancel = new Button { Content = "取消", IsCancel = true, MinWidth = 72 };
        void TrySave()
        {
            if (!BreakpointEditRules.TryValidate(
                    conditionBox.Text,
                    hitBox.Text,
                    logBox.Text,
                    out var error))
            {
                errorText.Text = error ?? "断点条件无效。";
                errorText.IsVisible = true;
                return;
            }

            dialog.Close(new BreakpointAdvancedEdit(
                BreakpointEditRules.NormalizeOptional(conditionBox.Text),
                BreakpointEditRules.NormalizeOptional(hitBox.Text),
                BreakpointEditRules.NormalizeOptional(logBox.Text)));
        }

        save.Click += (_, _) => TrySave();
        cancel.Click += (_, _) => dialog.Close((BreakpointAdvancedEdit?)null);
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                args.Handled = true;
                dialog.Close((BreakpointAdvancedEdit?)null);
            }
        };

        return await dialog.ShowDialog<BreakpointAdvancedEdit?>(this);
    }

} 
