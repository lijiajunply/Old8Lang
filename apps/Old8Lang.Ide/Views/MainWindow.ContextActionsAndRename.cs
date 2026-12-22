using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Views;
partial class MainWindow
{
    private LspRange CaptureLspSelectionRange()
    {
        var document = CodeEditor.Document;
        var (anchor, active, hasSelection) = CaptureSelection();
        var start = hasSelection ? Math.Min(anchor, active) : CodeEditor.CaretOffset;
        var end = hasSelection ? Math.Max(anchor, active) : CodeEditor.CaretOffset;
        if (document is not null)
        {
            start = ClampDocumentOffset(document, start);
            end = ClampDocumentOffset(document, end);
            var startLine = document.GetLineByOffset(start);
            var endLine = document.GetLineByOffset(end);
            return new LspRange(
                new LspPosition(startLine.LineNumber - 1, start - startLine.Offset),
                new LspPosition(endLine.LineNumber - 1, end - endLine.Offset));
        }

        return new LspRange(new LspPosition(0, 0), new LspPosition(0, 0));
    }

    private static bool RangesEqual(LspRange left, LspRange right)
        => left.Start.Line == right.Start.Line &&
           left.Start.Character == right.Start.Character &&
           left.End.Line == right.End.Line &&
           left.End.Character == right.End.Character;

    private Task<LspCodeAction?> ShowContextActionsDialogAsync(IReadOnlyList<LspCodeAction> actions)
        => _modalService.ShowModalAsync<LspCodeAction?>("代码操作", close =>
        {
            var choices = new List<CodeActionChoice>();
            foreach (var group in CodeActionMenuBuilder.Group(actions))
            {
                choices.Add(new CodeActionChoice(null, group.Title));
                choices.AddRange(group.Actions.Select(action => new CodeActionChoice(action)));
            }

            var list = new ListBox
            {
                ItemsSource = choices,
                MaxHeight = 300,
                ItemTemplate = new FuncDataTemplate<CodeActionChoice>((choice, _) =>
                {
                    var text = new TextBlock
                    {
                        Text = choice?.DisplayTitle ?? "",
                        FontSize = 13
                    };
                    if (choice?.IsHeader == true)
                    {
                        text.FontWeight = FontWeight.SemiBold;
                        text.Margin = new Thickness(0, 6, 0, 2);
                    }

                    return text;
                })
            };
            list.Classes.Add("xcode-list");
            var reasonText = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                IsVisible = false,
                Foreground = Services.ThemeResourceResolver.ResolveBrush("Status.Warning", "#E0A53C", this)
            };
            var applyButton = new Button { Content = "应用", IsDefault = true, MinWidth = 84 };
            applyButton.Classes.Add("xcode-accent-btn");
            var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 72 };
            cancelButton.Classes.Add("xcode-subtle-btn");

            CodeActionChoice? CurrentChoice()
                => list.SelectedIndex >= 0 && list.SelectedIndex < choices.Count
                    ? choices[list.SelectedIndex]
                    : null;

            void RefreshSelectionState()
            {
                var choice = CurrentChoice();
                var executable = choice?.IsExecutable == true;
                applyButton.IsEnabled = executable;
                reasonText.Text = choice is null
                    ? ""
                    : executable
                        ? ""
                        : $"不可用：{choice.UnavailableReason}";
                reasonText.IsVisible = !string.IsNullOrWhiteSpace(reasonText.Text);
            }

            void Accept()
            {
                var choice = CurrentChoice();
                if (choice is null || choice.IsHeader) return;
                if (!choice.IsExecutable)
                {
                    RefreshSelectionState();
                    return;
                }

                close(choice.Action);
            }

            var skippingHeader = false;
            applyButton.Click += (_, _) => Accept();
            cancelButton.Click += (_, _) => close(null);
            list.SelectionChanged += (_, _) =>
            {
                if (skippingHeader) return;
                var choice = CurrentChoice();
                if (choice is { IsHeader: true })
                {
                    var index = list.SelectedIndex;
                    var target = -1;
                    for (var i = index + 1; i < choices.Count; i++)
                    {
                        if (choices[i].IsHeader) continue;
                        target = i;
                        break;
                    }

                    if (target < 0)
                    {
                        for (var i = index - 1; i >= 0; i--)
                        {
                            if (choices[i].IsHeader) continue;
                            target = i;
                            break;
                        }
                    }

                    if (target >= 0)
                    {
                        skippingHeader = true;
                        list.SelectedIndex = target;
                        skippingHeader = false;
                        return;
                    }
                }

                RefreshSelectionState();
            };
            list.DoubleTapped += (_, _) => Accept();
            list.KeyDown += (_, args) =>
            {
                if (args.Key == Key.Enter)
                {
                    args.Handled = true;
                    Accept();
                }
                else if (args.Key == Key.Escape)
                {
                    args.Handled = true;
                    close(null);
                }
            };

            var preferredIndex = choices.FindIndex(choice => !choice.IsHeader && choice.IsExecutable);
            if (preferredIndex < 0) preferredIndex = choices.FindIndex(choice => !choice.IsHeader);
            list.SelectedIndex = preferredIndex;
            RefreshSelectionState();
            list.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                list.Focus();
                RefreshSelectionState();
            });

            return new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "选择要应用的 LSP 代码操作：", TextWrapping = TextWrapping.Wrap },
                    list,
                    reasonText,
                    new StackPanel
                    {
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancelButton, applyButton }
                    }
                }
            };
        }, width: 460);

    private void OnFormattingStarted(DocumentTabViewModel tab)
    {
        if (_vm?.ActiveTab != tab || CodeEditor.Document != tab.Document) return;
        var (anchor, active, hasSelection) = CaptureSelection();
        var caret = CodeEditor.TextArea.Caret.Location;
        _formattingViewSnapshot = new FormattingViewSnapshot(
            tab,
            tab.Document,
            anchor,
            active,
            hasSelection,
            caret.Line,
            caret.Column);
    }

    private void OnFormattingApplied(DocumentTabViewModel tab)
    {
        var snapshot = _formattingViewSnapshot;
        if (snapshot is null || !ReferenceEquals(snapshot.Tab, tab) || !ReferenceEquals(snapshot.Document, tab.Document))
        {
            return;
        }

        _formattingViewSnapshot = null;
        if (_vm?.ActiveTab != tab || CodeEditor.Document != tab.Document)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_vm?.ActiveTab != tab || CodeEditor.Document != snapshot.Document)
            {
                return;
            }

            var maxOffset = snapshot.Document.TextLength;
            var anchor = Math.Clamp(snapshot.Anchor, 0, maxOffset);
            var active = Math.Clamp(snapshot.Active, 0, maxOffset);
            RestoreSelection(anchor, active, snapshot.HasSelection && anchor != active);
            var line = Math.Clamp(snapshot.CaretLine, 1, Math.Max(1, snapshot.Document.LineCount));
            var column = Math.Max(1, snapshot.CaretColumn);
            CodeEditor.ScrollTo(line, column);
        });
    }

    private async void OnRenameSymbolRequested()
    {
        var currentName = !CodeEditor.TextArea.Selection.IsEmpty
            ? CodeEditor.TextArea.Selection.GetText()
            : null;
        await RenameSymbolAtOffsetAsync(CodeEditor.CaretOffset, currentName);
    }

    private async Task RenameSymbolAtOffsetAsync(int targetOffset, string? currentName = null)
    {
        if (_vm is null || _vm.ActiveTab is null || CodeEditor.Document is not { } document) return;
        if (_vm.ActiveTab.IsFormMode || !_vm.ActiveTab.IsOld8File)
        {
            _vm.StatusBarMessage = "重命名仅支持 .old8 源码文档。";
            return;
        }

        if (!_vm.ActiveTab.IsReadOnly && CodeEditor.IsReadOnly)
        {
            _vm.StatusBarMessage = "当前文档为只读，无法重命名。";
            return;
        }

        var offset = ClampDocumentOffset(document, targetOffset);
        var location = document.GetLocation(offset);
        if (currentName is null &&
            EditorContextSymbolTarget.TryGetIdentifierRange(document.Text, offset, out var nameStart, out var nameLength))
        {
            currentName = document.GetText(nameStart, nameLength);
        }

        var tab = _vm.ActiveTab;
        var version = document.Version;
        var newName = await ShowRenameSymbolDialogAsync(currentName);
        if (string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        if (_vm.ActiveTab != tab ||
            !ReferenceEquals(CodeEditor.Document, document) ||
            document.Version != version)
        {
            _vm.StatusBarMessage = "文档在重命名期间已变化，已取消。";
            return;
        }

        await _vm.RenameSymbolAsync(
            Math.Max(0, location.Line - 1),
            Math.Max(0, location.Column - 1),
            newName.Trim());
    }

    private Task<string?> ShowRenameSymbolDialogAsync(string? currentName)
        => _modalService.ShowModalAsync<string?>("重命名符号", close =>
        {
            var input = new TextBox
            {
                Text = currentName?.Trim() ?? string.Empty,
                FontSize = 13,
                PlaceholderText = "新名称"
            };
            var error = new TextBlock
            {
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                IsVisible = false,
                Foreground = Services.ThemeResourceResolver.ResolveBrush("Status.Error", "#F75464", this)
            };

            var okButton = new Button { Content = "重命名", IsDefault = true, MinWidth = 84 };
            okButton.Classes.Add("xcode-accent-btn");
            var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 72 };
            cancelButton.Classes.Add("xcode-subtle-btn");

            void TryAccept()
            {
                var value = input.Text?.Trim() ?? string.Empty;
                if (!System.Text.RegularExpressions.Regex.IsMatch(value, "^[A-Za-z_][A-Za-z0-9_]*$"))
                {
                    error.Text = "请输入有效的标识符（字母/下划线开头，仅字母、数字、下划线）。";
                    error.IsVisible = true;
                    input.Focus();
                    input.SelectAll();
                    return;
                }

                close(value);
            }

            okButton.Click += (_, _) => TryAccept();
            cancelButton.Click += (_, _) => close(null);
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
                    close(null);
                }
            };
            input.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                input.Focus();
                input.SelectAll();
            });

            return new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "输入新的符号名称（仅在 LSP 可证明绑定一致的位置改写）", TextWrapping = TextWrapping.Wrap },
                    input,
                    error,
                    new StackPanel
                    {
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancelButton, okButton }
                    }
                }
            };
        }, width: 380);

    private async void OnChangeSignatureImpactRequested()
    {
        if (_vm is null || CodeEditor.Document is null) return;
        if (_vm.ActiveTab is not { IsOld8File: true, IsFormMode: false } tab)
        {
            _vm.StatusBarMessage = "查看签名影响仅支持 .old8 源码文档。";
            return;
        }

        if (!_vm.IsLspRequestAvailable)
        {
            _vm.StatusBarMessage = "语言服务未启动，无法查看签名影响。";
            return;
        }

        var line = Math.Max(0, CodeEditor.TextArea.Caret.Line - 1);
        var column = Math.Max(0, CodeEditor.TextArea.Caret.Column - 1);
        var version = tab.DocumentVersion;
        var initial = await _vm.RequestChangeSignatureImpactAsync(line, column, filePath: tab.FilePath);
        if (initial is null)
        {
            if (string.IsNullOrWhiteSpace(_vm.StatusBarMessage) ||
                !_vm.StatusBarMessage.StartsWith("获取签名影响失败", StringComparison.Ordinal))
            {
                _vm.StatusBarMessage = "当前位置没有可分析的函数或参数签名。";
            }

            return;
        }

        if (!_vm.OpenTabs.Contains(tab) || tab.DocumentVersion != version)
        {
            _vm.StatusBarMessage = "文档已变化，已取消查看签名影响。";
            return;
        }

        await ShowChangeSignatureImpactDialogAsync(_vm, tab, version, line, column, initial);
    }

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
                actions = [.. actions.Where(action => action.Kind == "quickfix")];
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
