using Avalonia.Controls;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Views.Shell;

public partial class ReferencesPanelView : UserControl
{
    public ReferencesPanelView()
    {
        InitializeComponent();
    }

    private void OnReferenceSelected(object? sender, SelectionChangedEventArgs e)
    {
        _ = e;
        if (DataContext is not MainViewModel vm) return;
        var selected = sender switch
        {
            DataGrid dg => dg.SelectedItem,
            ListBox lb => lb.SelectedItem,
            _ => null
        };
        if (selected is ReferenceItemViewModel item)
        {
            _ = vm.OpenReferenceAsync(item);
        }
    }
}
