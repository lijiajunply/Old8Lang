using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Views.Shell;

public partial class HierarchyPanelView : UserControl
{
    public HierarchyPanelView()
    {
        InitializeComponent();
        HierarchyTree.AddHandler(TreeViewItem.ExpandedEvent, OnHierarchyNodeExpanded);
    }

    private async void OnHierarchyNodeExpanded(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        var treeItem = e.Source as TreeViewItem
            ?? (e.Source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true);
        if (treeItem?.DataContext is HierarchyNodeViewModel node)
        {
            await vm.ExpandHierarchyNodeAsync(node);
        }
    }

    private async void OnHierarchyTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || sender is not TreeView tv) return;
        if (tv.SelectedItem is HierarchyNodeViewModel { IsPlaceholder: false } node)
        {
            e.Handled = true;
            await vm.JumpToHierarchyNodeAsync(node);
        }
    }

    private async void OnHierarchyTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm || sender is not TreeView tv || e.Key != Key.Enter) return;
        if (tv.SelectedItem is HierarchyNodeViewModel { IsPlaceholder: false } node)
        {
            e.Handled = true;
            await vm.JumpToHierarchyNodeAsync(node);
        }
    }
}
