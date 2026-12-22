using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Services;

namespace Old8Lang.Ide.Views.Shell;

public partial class RefactorPreviewTabView : UserControl
{
    private RefactorPlan? _plan;
    private readonly Dictionary<string, CheckBox> _editCheckBoxes = new(StringComparer.Ordinal);

    public event Action<RefactorPlan, IReadOnlySet<string>>? ApplyRequested;
    public event Action? CancelRequested;

    public RefactorPreviewTabView()
    {
        InitializeComponent();
    }

    public void LoadPlan(RefactorPlan plan)
    {
        _plan = plan;
        _editCheckBoxes.Clear();
        EditChecklistPanel.Children.Clear();
        DiffLinesPanel.Children.Clear();

        TitleText.Text = plan.Title;
        ProvenBadgeText.Text = $"确定 {plan.ProvenCount} 处";
        UncertainBadgeText.Text = $"疑似 {plan.UncertainCount} 处";
        UncertainBadge.IsVisible = plan.UncertainCount > 0;

        IndexIncompleteBanner.IsVisible = !plan.IsWorkspaceIndexComplete;
        IndexIncompleteText.Text = $"工作区索引不完整：{plan.IndexIncompleteReason ?? "部分跨文件引用可能未检查"}";
        ApplyButton.IsEnabled = !plan.HasBlockers;

        var secondaryBrush = ThemeResourceResolver.ResolveBrush("Text.Secondary", "#9DA0A8", this);
        var warningBrush = ThemeResourceResolver.ResolveBrush("Status.Warning", "#E0A53C", this);

        foreach (var file in plan.FileChanges)
        {
            EditChecklistPanel.Children.Add(new TextBlock
            {
                Text = file.RelativePath,
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                Foreground = secondaryBrush,
                Margin = new Thickness(0, 4, 0, 2)
            });

            foreach (var edit in file.Edits)
            {
                var cb = new CheckBox
                {
                    IsChecked = edit.DefaultSelected,
                    IsEnabled = edit.Certainty != RefactorCertainty.Blocked,
                    Content = new TextBlock
                    {
                        Text = $"L{edit.Range.Start.Line + 1} · {edit.Explanation}",
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = edit.Certainty == RefactorCertainty.DynamicUncertain
                            ? warningBrush
                            : ThemeResourceResolver.ResolveBrush("Text.Primary", "#DFE1E5", this)
                    }
                };
                var capturedEdit = edit;
                cb.PointerEntered += (_, _) => RenderEditDiff(file, capturedEdit);
                _editCheckBoxes[edit.EditId] = cb;
                EditChecklistPanel.Children.Add(cb);
            }
        }

        var firstFile = plan.FileChanges.FirstOrDefault();
        var firstEdit = firstFile?.Edits.FirstOrDefault();
        if (firstFile is not null && firstEdit is not null)
        {
            RenderEditDiff(firstFile, firstEdit);
        }
    }

    private void RenderEditDiff(RefactorFileChange file, RefactorEditItem edit)
    {
        DiffLinesPanel.Children.Clear();
        var codeFont = new FontFamily("JetBrains Mono, SF Mono, Menlo, Consolas, monospace");
        var addedBg = ThemeResourceResolver.ResolveBrush("Diff.AddedBg", "#1F3626", this);
        var removedBg = ThemeResourceResolver.ResolveBrush("Diff.RemovedBg", "#3D2326", this);
        var primary = ThemeResourceResolver.ResolveBrush("Text.Primary", "#DFE1E5", this);
        var muted = ThemeResourceResolver.ResolveBrush("Text.Muted", "#747882", this);

        DiffLinesPanel.Children.Add(new TextBlock
        {
            Text = $"{file.RelativePath} : L{edit.Range.Start.Line + 1} ({edit.Category} / {edit.Certainty})",
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = muted,
            Margin = new Thickness(0, 0, 0, 6)
        });

        if (!string.IsNullOrEmpty(edit.OriginalText))
        {
            foreach (var line in edit.OriginalText.Replace("\r\n", "\n").Split('\n'))
            {
                DiffLinesPanel.Children.Add(new Border
                {
                    Background = removedBg,
                    Padding = new Thickness(8, 2),
                    CornerRadius = new CornerRadius(3),
                    Child = new TextBlock
                    {
                        Text = "- " + line,
                        FontFamily = codeFont,
                        FontSize = 12,
                        Foreground = primary
                    }
                });
            }
        }

        if (!string.IsNullOrEmpty(edit.NewText))
        {
            foreach (var line in edit.NewText.Replace("\r\n", "\n").Split('\n'))
            {
                DiffLinesPanel.Children.Add(new Border
                {
                    Background = addedBg,
                    Padding = new Thickness(8, 2),
                    CornerRadius = new CornerRadius(3),
                    Child = new TextBlock
                    {
                        Text = "+ " + line,
                        FontFamily = codeFont,
                        FontSize = 12,
                        Foreground = primary
                    }
                });
            }
        }
    }

    private void OnApplyClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_plan is null) return;
        var selected = _editCheckBoxes
            .Where(kv => kv.Value.IsChecked == true)
            .Select(kv => kv.Key)
            .ToHashSet(StringComparer.Ordinal);
        ApplyRequested?.Invoke(_plan, selected);
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        CancelRequested?.Invoke();
    }
}
