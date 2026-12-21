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

    private async Task<LspCodeAction?> ShowContextActionsDialogAsync(IReadOnlyList<LspCodeAction> actions)
    {
        var dialog = new Window
        {
            Title = "代码操作",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };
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
        var reasonText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };
        var applyButton = new Button { Content = "应用", IsDefault = true, MinWidth = 84 };
        var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };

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

            dialog.Close(choice.Action);
        }

        var skippingHeader = false;
        applyButton.Click += (_, _) => Accept();
        cancelButton.Click += (_, _) => dialog.Close((LspCodeAction?)null);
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
        void HandleKey(KeyEventArgs args)
        {
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                Accept();
            }
            else if (args.Key == Key.Escape)
            {
                args.Handled = true;
                dialog.Close((LspCodeAction?)null);
            }
        }

        list.KeyDown += (_, args) => HandleKey(args);
        dialog.KeyDown += (_, args) => HandleKey(args);

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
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
                    Children = { applyButton, cancelButton }
                }
            }
        };

        var preferredIndex = choices.FindIndex(choice => !choice.IsHeader && choice.IsExecutable);
        if (preferredIndex < 0) preferredIndex = choices.FindIndex(choice => !choice.IsHeader);
        list.SelectedIndex = preferredIndex;
        RefreshSelectionState();
        dialog.Opened += (_, _) =>
        {
            list.Focus();
            RefreshSelectionState();
        };
        return await dialog.ShowDialog<LspCodeAction?>(this);
    }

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

    private async Task<string?> ShowRenameSymbolDialogAsync(string? currentName)
    {
        var dialog = new Window
        {
            Title = "重命名符号",
            Width = 380,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };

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
            IsVisible = false
        };
        if (Application.Current?.TryFindResource("Status.Error", ActualThemeVariant, out var res) == true &&
            res is IBrush errorBrush)
        {
            error.Foreground = errorBrush;
        }

        var okButton = new Button { Content = "重命名", IsDefault = true, MinWidth = 84 };
        var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };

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

            dialog.Close((string?)value);
        }

        okButton.Click += (_, _) => TryAccept();
        cancelButton.Click += (_, _) => dialog.Close((string?)null);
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
                dialog.Close((string?)null);
            }
        };

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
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
                    Children = { okButton, cancelButton }
                }
            }
        };
        dialog.Opened += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
        return await dialog.ShowDialog<string?>(this);
    }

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

    private async Task ShowChangeSignatureImpactDialogAsync(
        MainViewModel vm,
        DocumentTabViewModel targetTab,
        int targetVersion,
        int line,
        int column,
        LspChangeSignatureImpactResult initial)
    {
        var dialog = new Window
        {
            Title = "签名影响与参数改名预览",
            Width = 980,
            Height = 680,
            MinWidth = 760,
            MinHeight = 480,
            CanResize = true,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };
        using var cts = new CancellationTokenSource();
        var closed = false;
        dialog.Closed += (_, _) =>
        {
            closed = true;
            cts.Cancel();
        };

        var view = SignatureImpactPresenter.Present(initial);
        string? invalidationReason = null;
        var busy = false;
        var targetFilePath = targetTab.FilePath;

        var titleText = new TextBlock { FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var subtitleText = new TextBlock { FontSize = 12, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap };
        var summaryText = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var indexText = new TextBlock { FontSize = 12, Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap };
        var errorText = new TextBlock { FontSize = 12, Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        var entriesPanel = new StackPanel { Spacing = 4 };
        var filesPanel = new StackPanel { Spacing = 10 };
        var newNameInput = new TextBox
        {
            Width = 210,
            FontSize = 13,
            PlaceholderText = "新参数名（仅预览与受限改名）"
        };
        var previewButton = new Button { Content = "重新计算预览", MinWidth = 104 };
        var applyButton = new Button { Content = "应用参数改名", IsDefault = true, MinWidth = 112 };
        var closeButton = new Button { Content = "关闭", IsCancel = true, MinWidth = 72 };
        var reasonText = new TextBlock { FontSize = 12, Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap };

        string? DisabledReason()
        {
            if (busy) return "正在分析签名影响…";
            if (!string.IsNullOrWhiteSpace(invalidationReason)) return invalidationReason;
            if (!vm.OpenTabs.Contains(targetTab) || targetTab.DocumentVersion != targetVersion)
            {
                return "目标文档版本已变化，预览已失效，请点击“重新计算预览”。";
            }

            if (!view.CanApply)
            {
                return string.IsNullOrWhiteSpace(view.ApplyDisabledReason)
                    ? "当前签名变更无法应用。"
                    : view.ApplyDisabledReason;
            }

            var inputName = newNameInput.Text?.Trim() ?? "";
            if (!string.Equals(view.NewName, inputName, StringComparison.Ordinal))
            {
                return "参数名已修改，请点击“重新计算预览”。";
            }

            return null;
        }

        void RefreshUi()
        {
            titleText.Text = view.Title;
            subtitleText.Text = view.Subtitle;
            summaryText.Text = view.Summary;
            indexText.IsVisible = !view.IsIndexComplete;
            indexText.Text = view.IsIndexComplete
                ? ""
                : $"工作区索引不完整：{view.IndexIncompleteReason ?? "调用点可能未穷举"}";

            entriesPanel.Children.Clear();
            if (!view.HasEntries)
            {
                entriesPanel.Children.Add(new TextBlock
                {
                    Text = "未发现声明、调用或候选位置。",
                    Foreground = Brushes.Gray,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            foreach (var category in Enum.GetValues<SignatureImpactCategory>())
            {
                var items = view.Entries.Where(entry => entry.Category == category).ToList();
                if (items.Count == 0) continue;
                entriesPanel.Children.Add(new TextBlock
                {
                    Text = $"{CategoryLabel(category)}（{items.Count}）",
                    FontWeight = FontWeight.SemiBold,
                    Margin = new Thickness(0, 8, 0, 2)
                });
                foreach (var entry in items)
                {
                    var button = new Button
                    {
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                        Padding = new Thickness(6, 4, 6, 4),
                        Content = new TextBlock
                        {
                            Text = entry.DisplayText,
                            FontSize = 12,
                            TextWrapping = TextWrapping.Wrap
                        }
                    };
                    var captured = entry;
                    button.Click += async (_, _) =>
                    {
                        if (closed) return;
                        await vm.JumpToSourceAsync(captured.FilePath, captured.Line, captured.Column);
                    };
                    entriesPanel.Children.Add(button);
                }
            }

            filesPanel.Children.Clear();
            if (!view.HasPreview)
            {
                filesPanel.Children.Add(new TextBlock
                {
                    Text = "输入新参数名并点击“重新计算预览”后，这里显示逐文件差异。",
                    Foreground = Brushes.Gray,
                    TextWrapping = TextWrapping.Wrap
                });
            }
            else
            {
                if (!view.CanApply && !string.IsNullOrWhiteSpace(view.ApplyDisabledReason))
                {
                    filesPanel.Children.Add(new Border
                    {
                        BorderBrush = Brushes.OrangeRed,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(8),
                        Child = new TextBlock
                        {
                            Text = $"无法应用：{view.ApplyDisabledReason}",
                            Foreground = Brushes.OrangeRed,
                            FontWeight = FontWeight.SemiBold,
                            TextWrapping = TextWrapping.Wrap
                        }
                    });
                }

                if (view.Files.Count == 0)
                {
                    filesPanel.Children.Add(new TextBlock
                    {
                        Text = "没有可预览的目标文件。",
                        Foreground = Brushes.Gray,
                        TextWrapping = TextWrapping.Wrap
                    });
                }

                foreach (var group in view.Files)
                {
                    var content = new StackPanel { Spacing = 6 };
                    content.Children.Add(new TextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(group.FilePath) ? group.Uri : group.FilePath,
                        FontWeight = FontWeight.SemiBold,
                        TextWrapping = TextWrapping.Wrap
                    });
                    content.Children.Add(new TextBlock
                    {
                        Text = $"{group.Entries.Count} 处影响 · {group.Edits.Count} 处拟修改" +
                               (group.DocumentVersion is { } docVersion ? $" · 文档版本 {docVersion}" : ""),
                        FontSize = 12,
                        Foreground = Brushes.Gray,
                        TextWrapping = TextWrapping.Wrap
                    });
                    if (group.HasDiff)
                    {
                        content.Children.Add(new TextBox
                        {
                            IsReadOnly = true,
                            AcceptsReturn = true,
                            TextWrapping = TextWrapping.NoWrap,
                            FontFamily = new Avalonia.Media.FontFamily("Menlo, Consolas, monospace"),
                            FontSize = 12,
                            MinHeight = 90,
                            MaxHeight = 220,
                            Text = group.Diff
                        });
                    }
                    else if (group.HasEdits)
                    {
                        content.Children.Add(new TextBlock
                        {
                            Text = "（服务未返回文本差异，仅包含拟修改位置）",
                            FontSize = 12,
                            Foreground = Brushes.Gray,
                            TextWrapping = TextWrapping.Wrap
                        });
                    }

                    filesPanel.Children.Add(new Border
                    {
                        BorderBrush = BorderBrush,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(10),
                        Child = content
                    });
                }
            }

            var disabledReason = DisabledReason();
            reasonText.Text = disabledReason ?? "";
            reasonText.IsVisible = !string.IsNullOrWhiteSpace(disabledReason);
            applyButton.IsEnabled = disabledReason is null;
            previewButton.IsEnabled = !busy;
            newNameInput.IsEnabled = !busy;
            errorText.IsVisible = !string.IsNullOrWhiteSpace(errorText.Text);
        }

        async Task RecomputeAsync()
        {
            if (busy || closed) return;
            if (!vm.OpenTabs.Contains(targetTab))
            {
                invalidationReason = "目标文档已关闭，签名影响预览已失效。";
                RefreshUi();
                return;
            }

            targetVersion = targetTab.DocumentVersion;
            var requestedName = newNameInput.Text?.Trim();
            busy = true;
            invalidationReason = null;
            errorText.Text = "";
            RefreshUi();
            try
            {
                var result = await vm.RequestChangeSignatureImpactAsync(
                    line,
                    column,
                    newName: string.IsNullOrWhiteSpace(requestedName) ? null : requestedName,
                    cancellationToken: cts.Token,
                    filePath: targetFilePath);
                if (closed) return;
                if (result is null)
                {
                    invalidationReason = string.IsNullOrWhiteSpace(vm.StatusBarMessage)
                        ? "无法获取签名影响，请稍后重试。"
                        : vm.StatusBarMessage;
                    return;
                }

                if (!vm.OpenTabs.Contains(targetTab))
                {
                    invalidationReason = "目标文档已关闭，签名影响预览已失效。";
                    return;
                }

                view = SignatureImpactPresenter.Present(
                    result,
                    string.IsNullOrWhiteSpace(requestedName) ? null : requestedName);
                targetVersion = targetTab.DocumentVersion;
            }
            catch (OperationCanceledException __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }
            finally
            {
                if (!closed)
                {
                    busy = false;
                    RefreshUi();
                }
            }
        }

        async Task ApplyAsync()
        {
            if (busy || closed) return;
            var disabledReason = DisabledReason();
            if (disabledReason is not null)
            {
                RefreshUi();
                return;
            }

            busy = true;
            errorText.Text = "";
            RefreshUi();
            try
            {
                var ok = await vm.ApplyChangeSignatureImpactAsync(view.Result);
                if (closed) return;
                if (!ok)
                {
                    invalidationReason = vm.LastWorkspaceEditResult?.Message
                                         ?? (string.IsNullOrWhiteSpace(vm.StatusBarMessage)
                                             ? "应用签名变更失败，未写入任何文件。"
                                             : vm.StatusBarMessage);
                    errorText.Text = invalidationReason;
                    return;
                }

                dialog.Close(true);
            }
            catch (OperationCanceledException __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }
            catch (Exception ex)
            {
                invalidationReason = $"应用签名变更异常：{ex.Message}。已中止，请检查相关文件。";
                errorText.Text = invalidationReason;
            }
            finally
            {
                if (!closed)
                {
                    busy = false;
                    RefreshUi();
                }
            }
        }

        previewButton.Click += async (_, _) => await RecomputeAsync();
        applyButton.Click += async (_, _) => await ApplyAsync();
        closeButton.Click += (_, _) => dialog.Close(false);
        newNameInput.KeyDown += async (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                await RecomputeAsync();
            }
        };
        newNameInput.TextChanged += (_, _) =>
        {
            if (!closed && !busy) RefreshUi();
        };

        var header = new StackPanel { Spacing = 4 };
        header.Children.Add(titleText);
        header.Children.Add(subtitleText);
        header.Children.Add(summaryText);
        header.Children.Add(indexText);
        header.Children.Add(errorText);

        var footerButtons = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock
                {
                    Text = "新参数名",
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                },
                newNameInput,
                previewButton,
                applyButton,
                closeButton
            }
        };
        var footer = new StackPanel
        {
            Spacing = 6,
            [DockPanel.DockProperty] = Dock.Bottom,
            Margin = new Thickness(0, 10, 0, 0),
            Children = { footerButtons, reasonText }
        };

        var entriesScroll = new ScrollViewer
        {
            Content = entriesPanel,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
        var filesScroll = new ScrollViewer
        {
            Content = filesPanel,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
        var leftBorder = new Border
        {
            BorderBrush = BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8),
            Child = entriesScroll
        };
        var rightBorder = new Border
        {
            BorderBrush = BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8),
            Child = filesScroll
        };
        var mainGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("360,*")
        };
        Grid.SetColumn(leftBorder, 0);
        Grid.SetColumn(rightBorder, 1);
        rightBorder.Margin = new Thickness(8, 0, 0, 0);
        mainGrid.Children.Add(leftBorder);
        mainGrid.Children.Add(rightBorder);

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(header, Dock.Top);
        header.Margin = new Thickness(0, 0, 0, 10);
        root.Children.Add(header);
        root.Children.Add(footer);
        root.Children.Add(mainGrid);
        dialog.Content = root;
        RefreshUi();
        dialog.Opened += (_, _) =>
        {
            newNameInput.Focus();
            newNameInput.SelectAll();
        };
        await dialog.ShowDialog<bool>(this);
    }

} 
