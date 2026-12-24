using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using AvaloniaEdit.Document;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Views;

partial class MainWindow
{
    private void OnShowBreakpointsClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        FocusBreakpointsList();
    }

    private async void OnEnableAllBreakpointsClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        await _vm.SetAllBreakpointsEnabledAsync(true);
        _ideMargin.InvalidateVisual();
    }

    private async void OnDisableAllBreakpointsClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        await _vm.SetAllBreakpointsEnabledAsync(false);
        _ideMargin.InvalidateVisual();
    }

    private async void OnRemoveAllBreakpointsClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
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
        _ = sender;
        _ = e;
        if (_vm is null || BreakpointsList.SelectedItem is not BreakpointItemViewModel breakpoint) return;
        await _vm.JumpToBreakpointAsync(breakpoint);
    }

    private void FocusBreakpointsList()
    {
        BreakpointsList.BringIntoView();
        BreakpointsList.Focus();
    }

    private Task<bool> ConfirmSaveAndRunAsync(string scriptLabel)
        => _modalService.ShowConfirmAsync(
            "保存并运行",
            $"项目配置有未保存的修改。\n先保存配置再运行脚本 “{scriptLabel}” 吗？",
            "保存并运行");

    private Task<bool> ConfirmSaveDirtyFilesAsync(IReadOnlyList<string> dirtyFiles)
    {
        var fileList = string.Join("\n", dirtyFiles.Take(8).Select(f => $"• {f}"));
        if (dirtyFiles.Count > 8) fileList += $"\n… 另有 {dirtyFiles.Count - 8} 个文件";
        return _modalService.ShowConfirmAsync(
            "保存未保存的修改",
            $"以下文件有未保存的修改，启动前是否一并保存？\n\n{fileList}",
            "保存并启动",
            "取消启动");
    }

    private Task<bool> ConfirmProjectTrustAsync(string root, IReadOnlyList<string> plugins) =>
        _modalService.ShowConfirmAsync(
            "是否信任此项目的 DSL 插件",
            $"项目 {root} 配置了 DSL 插件：\n\n{string.Join("\n", plugins.Select(item => $"• {item}"))}\n\n" +
            "信任后，编辑器会运行插件中的代码来检查和补全 DSL，插件拥有你的全部权限。只信任来源可靠的项目。\n" +
            "可以在命令面板中用“更改项目信任”修改。",
            "信任",
            "不信任",
            confirmIsDefault: false);

    private async Task<bool> ConfirmWorkspaceEditAsync(IReadOnlyList<WorkspaceEditPreviewItem> previews)
    {
        var errorBrush = Services.ThemeResourceResolver.ResolveBrush("Status.Error", "#F75464", this);
        var mutedBrush = Services.ThemeResourceResolver.ResolveBrush("Text.Muted", "#747882", this);
        var borderBrush = Services.ThemeResourceResolver.ResolveBrush("Border.Default", "#32353B", this);

        return await _modalService.ShowModalAsync<bool>($"确认多文件编辑（{previews.Count} 个文件）", close =>
        {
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
                        Foreground = errorBrush,
                        FontWeight = FontWeight.SemiBold
                    });
                }

                header.Children.Add(new TextBlock
                {
                    Text = item.Summary,
                    Foreground = mutedBrush,
                    TextWrapping = TextWrapping.Wrap
                });

                var diff = new TextBox
                {
                    IsReadOnly = true,
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.NoWrap,
                    FontFamily = new FontFamily("JetBrains Mono, SF Mono, Menlo, Consolas, monospace"),
                    FontSize = 12,
                    MaxHeight = 200,
                    Text = item.DiffText
                };
                filesPanel.Children.Add(new Border
                {
                    BorderBrush = borderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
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
            applyButton.Classes.Add("xcode-accent-btn");
            var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 72 };
            cancelButton.Classes.Add("xcode-subtle-btn");
            applyButton.Click += (_, _) => close(true);
            cancelButton.Click += (_, _) => close(false);

            return new DockPanel
            {
                MaxHeight = 520,
                Children =
                {
                    new StackPanel
                    {
                        [DockPanel.DockProperty] = Dock.Bottom,
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Margin = new Thickness(0, 10, 0, 0),
                        Children = { cancelButton, applyButton }
                    },
                    summary,
                    new ScrollViewer
                    {
                        Content = filesPanel,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                    }
                }
            };
        }, width: 760, maxHeight: 620);
    }

    private Task<string?> ChooseDebugBackendForIlAsync()
        => _modalService.ShowModalAsync<string?>("IL 模式源码调试", close =>
        {
            var message = new TextBlock
            {
                Text = "当前运行模式为 IL，IL 运行不会停在源码断点。\n请选择本次临时调试后端（不改变默认 IL 模式），或取消：",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            };

            var vmButton = new Button { Content = "使用 VM 临时调试", IsDefault = true, MinWidth = 126 };
            vmButton.Classes.Add("xcode-accent-btn");
            var interpreterButton = new Button { Content = "使用解释模式临时调试", MinWidth = 146 };
            interpreterButton.Classes.Add("xcode-subtle-btn");
            var cancelButton = new Button { Content = "取消", IsCancel = true, MinWidth = 70 };
            cancelButton.Classes.Add("xcode-subtle-btn");
            vmButton.Click += (_, _) => close("vm");
            interpreterButton.Click += (_, _) => close("interpreter");
            cancelButton.Click += (_, _) => close(null);

            return new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    message,
                    new StackPanel
                    {
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancelButton, interpreterButton, vmButton }
                    }
                }
            };
        }, width: 480);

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

    private Task<NavigationLocation?> ChooseNavigationLocationAsync(IReadOnlyList<NavigationLocation> locations)
    {
        if (locations.Count == 0) return Task.FromResult<NavigationLocation?>(null);
        var title = locations.Count == 2 ? "选择位置（2 处）" : $"选择位置（{locations.Count} 处）";
        return _modalService.ShowModalAsync<NavigationLocation?>(title, close =>
        {
            var list = new ListBox
            {
                ItemsSource = locations.Select((location, index) =>
                    $"{index + 1}. {Path.GetFileName(location.FilePath)}:{location.Line}:{location.Column}  {location.FilePath}").ToList(),
                MaxHeight = 260,
                MinHeight = 140
            };
            list.Classes.Add("xcode-list");
            list.SelectedIndex = 0;

            var jumpBtn = new Button { Content = "跳转", IsDefault = true, MinWidth = 80 };
            jumpBtn.Classes.Add("xcode-accent-btn");
            var cancelBtn = new Button { Content = "取消", IsCancel = true, MinWidth = 72 };
            cancelBtn.Classes.Add("xcode-subtle-btn");

            void Commit()
            {
                var chosen = list.SelectedIndex >= 0 && list.SelectedIndex < locations.Count
                    ? locations[list.SelectedIndex]
                    : null;
                close(chosen);
            }

            jumpBtn.Click += (_, _) => Commit();
            cancelBtn.Click += (_, _) => close(null);
            list.DoubleTapped += (_, _) => Commit();

            return new DockPanel
            {
                Children =
                {
                    new StackPanel
                    {
                        [DockPanel.DockProperty] = Dock.Bottom,
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Margin = new Thickness(0, 10, 0, 0),
                        Children = { cancelBtn, jumpBtn }
                    },
                    new TextBlock
                    {
                        [DockPanel.DockProperty] = Dock.Top,
                        Text = $"找到 {locations.Count} 个候选位置，请选择后再跳转（Esc 取消）：",
                        Margin = new Thickness(0, 0, 0, 8)
                    },
                    list
                }
            };
        }, width: 560);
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
        _ = e;
        if (sender is TextBox { DataContext: EnvFormRow row }) row.CommitValue();
    }

    private void OnEnvRowKeyCommit(object? sender, RoutedEventArgs e)
    {
        _ = e;
        if (sender is TextBox { DataContext: EnvFormRow row }) row.CommitKey();
    }

    private void OnProjectScriptRowNameCommit(object? sender, RoutedEventArgs e)
    {
        _ = e;
        if (sender is TextBox { DataContext: ProjectScriptFormRow row }) row.CommitName();
    }

    private void OnProjectEnvRowKeyCommit(object? sender, RoutedEventArgs e)
    {
        _ = e;
        if (sender is TextBox { DataContext: ProjectEnvVariableRow row }) row.CommitKey();
    }

    private async void OnSaveAsClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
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
