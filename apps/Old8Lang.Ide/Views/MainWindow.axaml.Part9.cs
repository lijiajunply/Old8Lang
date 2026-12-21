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
    private void OnShowBreakpointsClicked(object? sender, RoutedEventArgs e) => FocusBreakpointsList();

    private async void OnEnableAllBreakpointsClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        await _vm.SetAllBreakpointsEnabledAsync(true);
        _ideMargin.InvalidateVisual();
    }

    private async void OnDisableAllBreakpointsClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        await _vm.SetAllBreakpointsEnabledAsync(false);
        _ideMargin.InvalidateVisual();
    }

    private async void OnRemoveAllBreakpointsClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || _vm.Debug.Breakpoints.Count == 0) return;
        var count = _vm.Debug.Breakpoints.Count;
        if (!await ShowConfirmDialogAsync(
                "删除所有断点",
                $"将从列表和当前调试会话中移除全部 {count} 个断点；此操作不能撤销，断点配置也会一并清除。",
                "删除全部"))
        {
            return;
        }

        await _vm.RemoveAllBreakpointsAsync();
        _ideMargin.InvalidateVisual();
    }

    private async void OnBreakpointListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm is null || BreakpointsList.SelectedItem is not BreakpointItemViewModel breakpoint) return;
        await _vm.JumpToBreakpointAsync(breakpoint);
    }

    private void FocusBreakpointsList()
    {
        BreakpointsList.BringIntoView();
        BreakpointsList.Focus();
    }

    private async Task<bool> ConfirmSaveAndRunAsync(string scriptLabel)
    {
        var confirmed = false;
        var dialog = new Window
        {
            Title = "保存并运行",
            Width = 440,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };

        var message = new TextBlock
        {
            Text = $"项目配置有未保存的修改。\n先保存配置再运行脚本 “{scriptLabel}” 吗？",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        };

        var saveButton = new Button { Content = "保存并运行", IsDefault = true, MinWidth = 92 };
        var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };
        saveButton.Click += (_, _) =>
        {
            confirmed = true;
            dialog.Close();
        };
        cancelButton.Click += (_, _) => dialog.Close();

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 4,
            Children =
            {
                message,
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Children = { saveButton, cancelButton }
                }
            }
        };

        await dialog.ShowDialog(this);
        return confirmed;
    }

    private async Task<bool> ConfirmSaveDirtyFilesAsync(IReadOnlyList<string> dirtyFiles)
    {
        var confirmed = false;
        var dialog = new Window
        {
            Title = "保存未保存的修改",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };

        var fileList = string.Join("\n", dirtyFiles.Take(8).Select(f => $"• {f}"));
        if (dirtyFiles.Count > 8) fileList += $"\n… 另有 {dirtyFiles.Count - 8} 个文件";
        var message = new TextBlock
        {
            Text = $"以下文件有未保存的修改，启动前是否一并保存？\n\n{fileList}",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        };

        var saveButton = new Button { Content = "保存并启动", IsDefault = true, MinWidth = 96 };
        var cancelButton = new Button { Content = "取消启动", IsCancel = true, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) };
        saveButton.Click += (_, _) =>
        {
            confirmed = true;
            dialog.Close();
        };
        cancelButton.Click += (_, _) => dialog.Close();

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 4,
            Children =
            {
                message,
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Children = { saveButton, cancelButton }
                }
            }
        };

        await dialog.ShowDialog(this);
        return confirmed;
    }

    private async Task<bool> ConfirmWorkspaceEditAsync(IReadOnlyList<WorkspaceEditPreviewItem> previews)
    {
        var confirmed = false;
        var dialog = new Window
        {
            Title = $"确认多文件编辑（{previews.Count} 个文件）",
            Width = 780,
            Height = 580,
            MinWidth = 560,
            MinHeight = 360,
            CanResize = true,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };

        var filesPanel = new StackPanel { Spacing = 10 };
        for (var index = 0; index < previews.Count; index++)
        {
            var item = previews[index];
            var conflict = string.IsNullOrWhiteSpace(item.Conflict) ? null : $"冲突：{item.Conflict}";
            var status = (item.IsOpen ? "打开文档" : "磁盘文件") + (item.IsDirty ? "（未保存）" : "");
            var header = new StackPanel { Spacing = 2 };
            header.Children.Add(new TextBlock
            {
                Text = $"{index + 1}. {item.FilePath}（{item.EditCount} 处编辑 · {status}）",
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            if (conflict is not null)
            {
                header.Children.Add(new TextBlock
                {
                    Text = conflict,
                    Foreground = Brushes.OrangeRed,
                    FontWeight = FontWeight.SemiBold
                });
            }

            header.Children.Add(new TextBlock
            {
                Text = item.Summary,
                Foreground = Brushes.Gray,
                TextWrapping = TextWrapping.Wrap
            });

            var diff = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = new Avalonia.Media.FontFamily("Menlo, Consolas, monospace"),
                FontSize = 12,
                MaxHeight = 220,
                Text = item.DiffText
            };
            filesPanel.Children.Add(new Border
            {
                BorderBrush = BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10),
                Child = new StackPanel
                {
                    Spacing = 6,
                    Children = { header, diff }
                }
            });
        }

        var summary = new TextBlock
        {
            Text = previews.Any(item => !string.IsNullOrWhiteSpace(item.Conflict))
                ? $"共 {previews.Count} 个文件将被修改，其中包含冲突；确认前会重新核对全部目标快照。"
                : $"以下 {previews.Count} 个文件将被一并修改；提交前会重新核对全部目标快照，任一目标变化即整组中止，请确认：",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };

        var applyButton = new Button { Content = "应用更改", IsDefault = true, MinWidth = 92 };
        var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };
        applyButton.Click += (_, _) =>
        {
            confirmed = true;
            dialog.Close();
        };
        cancelButton.Click += (_, _) => dialog.Close();

        dialog.Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                new StackPanel
                {
                    [DockPanel.DockProperty] = Dock.Bottom,
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Margin = new Thickness(0, 10, 0, 0),
                    Children = { applyButton, cancelButton }
                },
                summary,
                new ScrollViewer
                {
                    Content = filesPanel,
                    VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
                }
            }
        };

        await dialog.ShowDialog(this);
        return confirmed;
    }

    private async Task<string?> ChooseDebugBackendForIlAsync()
    {
        string? chosen = null;
        var dialog = new Window
        {
            Title = "IL 模式源码调试",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };

        var message = new TextBlock
        {
            Text = "当前运行模式为 IL，IL 运行不会停在源码断点。\n请选择本次临时调试后端（不改变默认 IL 模式），或取消：",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        };

        var vmButton = new Button { Content = "使用 VM 临时调试", IsDefault = true, MinWidth = 126 };
        var interpreterButton = new Button { Content = "使用解释模式临时调试", MinWidth = 146, Margin = new Thickness(8, 0, 0, 0) };
        var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 70, Margin = new Thickness(8, 0, 0, 0) };
        vmButton.Click += (_, _) =>
        {
            chosen = "vm";
            dialog.Close();
        };
        interpreterButton.Click += (_, _) =>
        {
            chosen = "interpreter";
            dialog.Close();
        };
        cancelButton.Click += (_, _) => dialog.Close();

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 4,
            Children =
            {
                message,
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Children = { vmButton, interpreterButton, cancelButton }
                }
            }
        };

        await dialog.ShowDialog(this);
        return chosen;
    }

    private void OnNavigationRestore(NavigationLocation location)
    {
        if (_vm?.ActiveTab is not { } tab || CodeEditor.Document is not { } document) return;
        if (!string.Equals(tab.FilePath, location.FilePath, StringComparison.OrdinalIgnoreCase)) return;
        var selection = location.Selection;
        if (selection is null) return;
        var start = SelectionOffset(document, selection.StartLine, selection.StartColumn);
        var end = SelectionOffset(document, selection.EndLine, selection.EndColumn);
        if (end < start) (start, end) = (end, start);
        if (end == start)
        {
            CodeEditor.CaretOffset = start;
        }
        else
        {
            CodeEditor.Select(start, end - start);
        }

        FocusCodeEditorCore();
    }

    private static int SelectionOffset(TextDocument document, int line, int column)
    {
        if (document.LineCount <= 0) return 0;
        var lineNumber = Math.Clamp(line, 1, document.LineCount);
        var docLine = document.GetLineByNumber(lineNumber);
        return Math.Clamp(docLine.Offset + Math.Max(0, column - 1), docLine.Offset, docLine.EndOffset);
    }

    private async Task<NavigationLocation?> ChooseNavigationLocationAsync(IReadOnlyList<NavigationLocation> locations)
    {
        if (locations.Count == 0) return null;
        NavigationLocation? chosen = null;
        var list = new ListBox
        {
            ItemsSource = locations.Select((location, index) =>
                $"{index + 1}. {Path.GetFileName(location.FilePath)}:{location.Line}:{location.Column}  {location.FilePath}").ToList(),
            MaxHeight = 260,
            MinHeight = 160
        };
        list.SelectedIndex = 0;

        var dialog = new Window
        {
            Title = locations.Count == 2 ? "选择位置（2 处）" : $"选择位置（{locations.Count} 处）",
            Width = 560,
            Height = 380,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background,
            Content = new DockPanel
            {
                Margin = new Thickness(16),
                Children =
                {
                    new StackPanel
                    {
                        [DockPanel.DockProperty] = Dock.Bottom,
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Margin = new Thickness(0, 10, 0, 0),
                        Children =
                        {
                            new Button { Content = "跳转", IsDefault = true, MinWidth = 80 },
                            new Button { Content = "取消", IsCancel = true, MinWidth = 72 }
                        }
                    },
                    new TextBlock
                    {
                        [DockPanel.DockProperty] = Dock.Top,
                        Text = $"找到 {locations.Count} 个候选位置，请选择后再跳转（Esc 取消）：",
                        Margin = new Thickness(0, 0, 0, 8)
                    },
                    list
                }
            }
        };
        var buttons = ((StackPanel)((DockPanel)dialog.Content!).Children[0]).Children;
        ((Button)buttons[0]).Click += (_, _) =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < locations.Count)
            {
                chosen = locations[list.SelectedIndex];
            }

            dialog.Close();
        };
        ((Button)buttons[1]).Click += (_, _) => dialog.Close();
        list.DoubleTapped += (_, _) =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < locations.Count)
            {
                chosen = locations[list.SelectedIndex];
            }

            dialog.Close();
        };
        await dialog.ShowDialog(this);
        return chosen;
    }

    private void OnReferenceSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox { SelectedItem: ReferenceItemViewModel item }) return;
        _ = _vm.OpenReferenceAsync(item);
    }

    private void OnHierarchyNodeExpanded(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var treeItem = e.Source as TreeViewItem
            ?? (e.Source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true);
        if (treeItem?.DataContext is HierarchyNodeViewModel node)
        {
            _ = _vm.ExpandHierarchyNodeAsync(node);
        }
    }

    private async void OnHierarchyTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is HierarchyNodeViewModel { IsPlaceholder: false } node)
        {
            e.Handled = true;
            await _vm.JumpToHierarchyNodeAsync(node);
        }
    }

    private async void OnHierarchyTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null || sender is not TreeView tv || e.Key != Key.Enter) return;
        if (tv.SelectedItem is HierarchyNodeViewModel { IsPlaceholder: false } node)
        {
            e.Handled = true;
            await _vm.JumpToHierarchyNodeAsync(node);
        }
    }

    private void OnNavigateToLocation(string filePath, int line, int column)
    {
        if (_vm?.ActiveTab is { IsFormMode: true } formTab)
        {
            formTab.IsFormMode = false;
        }

        if (CodeEditor.Document is null || line <= 0) return;
        var clampedLine = Math.Clamp(line, 1, CodeEditor.Document.LineCount);
        var docLine = CodeEditor.Document.GetLineByNumber(clampedLine);
        var clampedCol = Math.Clamp(column - 1, 0, docLine.Length);
        CodeEditor.CaretOffset = docLine.Offset + clampedCol;
        CodeEditor.ScrollTo(clampedLine, clampedCol + 1);
        FocusCodeEditorCore();
    }

    private void OnEnvRowValueCommit(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: EnvFormRow row }) row.CommitValue();
    }

    private void OnEnvRowKeyCommit(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: EnvFormRow row }) row.CommitKey();
    }

    private void OnProjectScriptRowNameCommit(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: ProjectScriptFormRow row }) row.CommitName();
    }

    private void OnProjectEnvRowKeyCommit(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: ProjectEnvVariableRow row }) row.CommitKey();
    }

    private async void OnSaveAsClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm?.ActiveTab is not { } tab) return;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "另存为",
            SuggestedFileName = tab.Title,
            DefaultExtension = Path.GetExtension(tab.FilePath).TrimStart('.'),
            FileTypeChoices =
            [
                new FilePickerFileType("Old8Lang 源码") { Patterns = ["*.old8"] },
                new FilePickerFileType("环境文件") { Patterns = [".env*", "*.env"] },
                new FilePickerFileType("所有文件") { Patterns = ["*"] }
            ]
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await _vm.SaveActiveDocumentAsAsync(path);
        }
    }

} 
