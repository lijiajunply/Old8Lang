using System.ComponentModel;
using Old8Lang.Ide.Models;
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
    private async Task<bool> ShowConfirmDialogAsync(string title, string message, string confirmLabel)
    {
        var result = false;

        var cancelBtn = new Button { Content = "取消" };
        cancelBtn.Classes.Add("xcode-subtle-btn");

        var confirmBtn = new Button { Content = confirmLabel };
        confirmBtn.Classes.Add("xcode-accent-btn");
        confirmBtn.Classes.Add("edge-dialog-corner");

        var buttonRow = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancelBtn, confirmBtn }
        };

        var dialog = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = Application.Current?.FindResource("Surface.Popup") as IBrush ?? Background,
            Content = new StackPanel
            {
                Spacing = 12,
                Margin = new Thickness(18, 16),
                Children =
                {
                    new TextBlock
                    {
                        Text = title,
                        FontSize = 14,
                        FontWeight = FontWeight.SemiBold
                    },
                    new TextBlock
                    {
                        Text = message,
                        FontSize = 12.5,
                        TextWrapping = TextWrapping.Wrap
                    },
                    buttonRow
                }
            }
        };

        cancelBtn.Click += (_, _) => dialog.Close();
        confirmBtn.Click += (_, _) =>
        {
            result = true;
            dialog.Close();
        };
        dialog.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                args.Handled = true;
                dialog.Close();
            }
        };

        await dialog.ShowDialog(this);
        return result;
    }

    private async void OnOutlineSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm?.ActiveTab is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is LspDocumentSymbol sym)
        {
            await _vm.JumpToSourceAsync(_vm.ActiveTab.FilePath, sym.SelectionRange.Start.Line + 1, sym.SelectionRange.Start.Character + 1);
        }
    }

    private async void OnSearchMatchSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is TextSearchMatch match)
        {
            await _vm.JumpToSourceAsync(match.FilePath, match.Line, match.Column + 1);
        }
    }

    private async void OnAstNodeSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm?.ActiveTab is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is AstTreeItemViewModel { Location: { } loc })
        {
            await _vm.JumpToSourceAsync(loc.FilePath ?? _vm.ActiveTab.FilePath, loc.Line, loc.Column + 1);
        }
    }

    private async void OnVmInstructionSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is VmInstructionDto { HasSourceMapping: true } inst)
        {
            await _vm.JumpToSourceAsync(inst.SourceFile, inst.SourceLine, inst.SourceColumn + 1);
        }
    }

    private async void OnIlInstructionSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is IlInstructionDto { HasSourceMapping: true } inst)
        {
            await _vm.JumpToSourceAsync(inst.SourceFile, inst.SourceLine, inst.SourceColumn + 1);
        }
    }

    private async void OnProblemSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is ProblemItemViewModel p)
        {
            await _vm.JumpToSourceAsync(p.FilePath, p.Line, p.Column);
        }
    }

    private async void OnTestCaseSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is TestCaseRowViewModel testCase && testCase.Line > 0)
        {
            await _vm.JumpToSourceAsync(testCase.FilePath, testCase.Line, testCase.Column + 1);
        }
    }

    private async void OnDebugFrameSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is DapStackFrame frame)
        {
            await _vm.SelectDebugFrameAsync(frame);
        }
    }

    private async void OnProfiledFunctionSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is FunctionBarItem item)
        {
            await _vm.JumpToProfiledFunctionAsync(item);
        }
    }

    private sealed class Old8CompletionData(
        string text,
        string insertText,
        string description,
        LspTextEdit? textEdit = null,
        bool isSnippet = false,
        int trailingRemoval = 0,
        IReadOnlyList<LspTextEdit>? additionalTextEdits = null,
        Action<string>? reportStatus = null,
        CompletionEditSnapshot? snapshot = null,
        double priority = 0,
        Action? onAccepted = null,
        Action<SnippetExpander.Result, int>? snippetAccepted = null,
        int kind = 0,
        string? documentation = null) : ICompletionData
    {
        private object? _content;

        public Avalonia.Media.IImage? Image => null;
        public string Text => text;
        public object Content => _content ??= CreateContent();

        private object CreateContent()
        {
            var hasDescription = !string.IsNullOrWhiteSpace(description) && text != description;
            if (kind == 0 && !hasDescription && string.IsNullOrWhiteSpace(documentation))
            {
                return text;
            }

            var panel = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 8
            };
            if (kind != 0)
            {
                panel.Children.Add(new PackIconCodicons
                {
                    Kind = MapKind(kind),
                    Width = 14,
                    Height = 14,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                });
            }

            panel.Children.Add(new TextBlock
            {
                Text = text,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            });
            if (hasDescription)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = description,
                    Opacity = 0.72,
                    MaxWidth = 280,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                });
            }

            var tipContent = new StackPanel { Spacing = 4, MaxWidth = 520 };
            tipContent.Children.Add(new TextBlock
            {
                Text = text,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            if (hasDescription)
            {
                tipContent.Children.Add(new TextBlock
                {
                    Text = description,
                    TextWrapping = TextWrapping.Wrap,
                    Opacity = 0.85
                });
            }

            if (!string.IsNullOrWhiteSpace(documentation))
            {
                tipContent.Children.Add(new TextBlock
                {
                    Text = documentation,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            ToolTip.SetTip(panel, tipContent);
            var accessible = string.Join(" ", new[] { text, description, documentation }
                .Where(part => !string.IsNullOrWhiteSpace(part)));
            AutomationProperties.SetName(panel, accessible);
            return panel;
        }

        private static PackIconCodiconsKind MapKind(int value) => value switch
        {
            2 or 3 or 4 => PackIconCodiconsKind.SymbolMethod,
            5 => PackIconCodiconsKind.SymbolField,
            6 => PackIconCodiconsKind.SymbolVariable,
            7 or 22 => PackIconCodiconsKind.SymbolClass,
            8 => PackIconCodiconsKind.SymbolInterface,
            9 or 19 => PackIconCodiconsKind.SymbolNamespace,
            10 => PackIconCodiconsKind.SymbolProperty,
            12 or 21 => PackIconCodiconsKind.SymbolConstant,
            13 => PackIconCodiconsKind.SymbolEnum,
            14 => PackIconCodiconsKind.SymbolKeyword,
            15 => PackIconCodiconsKind.SymbolSnippet,
            16 => PackIconCodiconsKind.SymbolColor,
            17 => PackIconCodiconsKind.SymbolFile,
            18 => PackIconCodiconsKind.SymbolStructure,
            20 => PackIconCodiconsKind.SymbolEnumMember,
            23 => PackIconCodiconsKind.SymbolEvent,
            24 => PackIconCodiconsKind.SymbolOperator,
            25 => PackIconCodiconsKind.SymbolVariable,
            _ => PackIconCodiconsKind.SymbolMisc
        };

        public object Description => description;
        public double Priority => priority;

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            var document = textArea.Document;
            if (snapshot is not null)
            {
                if (!CompletionInsertionGuard.TryResolveRange(
                        document.Text,
                        textArea.Caret.Offset,
                        document.Version,
                        snapshot,
                        textEdit,
                        additionalTextEdits is { Count: > 0 },
                        out var mappedStart,
                        out var mappedEnd,
                        out _,
                        out var guardError))
                {
                    reportStatus?.Invoke($"补全已取消：{guardError}");
                    return;
                }

                if (additionalTextEdits is { Count: > 0 })
                {
                    CompleteWithAdditionalEdits(document, textArea, mappedStart, mappedEnd);
                    return;
                }

                Insert(document, mappedStart, mappedEnd - mappedStart, textArea);
                return;
            }

            int mainStart;
            int mainEnd;
            if (textEdit is { } edit)
            {
                if (!TextEditApplier.TryGetOffsets(
                        document.Text,
                        edit.Range,
                        out mainStart,
                        out mainEnd,
                        out var rangeError))
                {
                    reportStatus?.Invoke($"补全已取消：{rangeError}");
                    return;
                }
            }
            else
            {
                mainStart = Math.Clamp(completionSegment.Offset, 0, document.TextLength);
                mainEnd = Math.Clamp(
                    completionSegment.Offset + completionSegment.Length,
                    mainStart,
                    document.TextLength);
            }

            if (additionalTextEdits is { Count: > 0 })
            {
                CompleteWithAdditionalEdits(document, textArea, mainStart, mainEnd);
                return;
            }

            Insert(document, mainStart, mainEnd - mainStart, textArea);
        }

        private void CompleteWithAdditionalEdits(
            TextDocument document,
            TextArea textArea,
            int mainStart,
            int mainEnd)
        {
            var originalText = document.Text;
            var expanded = isSnippet ? SnippetExpander.Expand(insertText) : null;
            var mainNewText = expanded?.Text ?? insertText;
            var mainCaretInNewText = expanded?.CaretOffset ?? mainNewText.Length;
            if (!TextEditApplier.TryApplyCompletionEdits(
                    originalText,
                    mainStart,
                    mainEnd,
                    mainNewText,
                    mainCaretInNewText,
                    additionalTextEdits,
                    out var updatedText,
                    out var newCaret,
                    out var error,
                    trailingRemoval))
            {
                reportStatus?.Invoke($"补全已取消：{error}");
                return;
            }

            // 主编辑与附加编辑合并为一次完整替换，保证单次撤销且失败时不破坏文档。
            document.UndoStack.StartUndoGroup();
            try
            {
                document.Replace(0, document.TextLength, updatedText);
            }
            finally
            {
                document.UndoStack.EndUndoGroup();
            }

            textArea.Caret.Offset = Math.Clamp(newCaret, 0, document.TextLength);
            onAccepted?.Invoke();
            if (expanded is not null)
            {
                var mainStartInUpdatedText = TextEditApplier.GetUpdatedMainStartOffset(
                    originalText,
                    mainStart,
                    additionalTextEdits);
                snippetAccepted?.Invoke(expanded, mainStartInUpdatedText);
            }
        }

        private void Insert(TextDocument document, int offset, int length, TextArea textArea)
        {
            if (isSnippet)
            {
                var expanded = SnippetExpander.Expand(insertText);
                document.Replace(offset, length, expanded.Text);
                textArea.Caret.Offset = offset + expanded.CaretOffset;
                snippetAccepted?.Invoke(expanded, offset);
            }
            else
            {
                var newText = insertText;
                document.Replace(offset, length, newText);
                var caret = offset + newText.Length;
                // 字符串值补全时吞掉原字符串剩余部分，包括编辑器自动闭合的引号。
                if (trailingRemoval > 0 && caret + trailingRemoval <= document.TextLength)
                {
                    document.Remove(caret, trailingRemoval);
                }

                textArea.Caret.Offset = caret;
            }

            onAccepted?.Invoke();
        }

    }
} 
