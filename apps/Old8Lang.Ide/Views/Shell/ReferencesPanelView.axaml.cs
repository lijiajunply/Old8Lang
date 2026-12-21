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
        if (DataContext is not MainViewModel vm || sender is not ListBox { SelectedItem: ReferenceItemViewModel item }) return;
        _ = vm.OpenReferenceAsync(item);
    }
}
