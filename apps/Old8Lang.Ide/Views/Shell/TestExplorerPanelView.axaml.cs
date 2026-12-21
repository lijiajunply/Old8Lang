using Avalonia.Controls;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Views.Shell;

public partial class TestExplorerPanelView : UserControl
{
    public TestExplorerPanelView()
    {
        InitializeComponent();
    }

    private async void OnTestCaseSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || sender is not ListBox lb) return;
        if (lb.SelectedItem is TestCaseRowViewModel testCase && testCase.Line > 0)
        {
            await vm.JumpToSourceAsync(testCase.FilePath, testCase.Line, testCase.Column + 1);
        }
    }
}
