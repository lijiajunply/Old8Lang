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

/// <summary>Partial implementation split from MainWindow.axaml.Part7.</summary>
partial class MainWindow
{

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
