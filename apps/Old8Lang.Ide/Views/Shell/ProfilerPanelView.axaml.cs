using Avalonia.Controls;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Views.Shell;

public partial class ProfilerPanelView : UserControl
{
    public ProfilerPanelView()
    {
        InitializeComponent();
    }

    private async void OnProfiledFunctionSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || sender is not ListBox lb) return;
        if (lb.SelectedItem is FunctionBarItem item)
        {
            await vm.JumpToProfiledFunctionAsync(item);
        }
    }
}
