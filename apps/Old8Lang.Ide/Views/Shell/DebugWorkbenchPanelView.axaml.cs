using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Views.Shell;

public partial class DebugWorkbenchPanelView : UserControl
{
    public DebugWorkbenchPanelView()
    {
        InitializeComponent();
    }

    private async void OnCallStackSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _ = e;
        if (DataContext is not MainViewModel vm || sender is not ListBox { SelectedItem: DapStackFrame frame }) return;
        await vm.SelectDebugFrameAsync(frame);
    }

    private async void OnBreakpointDoubleTapped(object? sender, TappedEventArgs e)
    {
        _ = e;
        if (DataContext is not MainViewModel vm || sender is not ListBox { SelectedItem: BreakpointItemViewModel bp }) return;
        await vm.JumpToBreakpointAsync(bp);
    }

    private async void OnWatchInputKeyDown(object? sender, KeyEventArgs e)
    {
        _ = sender;
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await AddCurrentWatchAsync();
    }

    private async void OnAddWatchClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        await AddCurrentWatchAsync();
    }

    private async Task AddCurrentWatchAsync()
    {
        if (DataContext is not MainViewModel vm) return;
        var expr = vm.Debug.WatchExpression?.Trim();
        if (string.IsNullOrWhiteSpace(expr)) return;
        vm.Debug.AddWatch(expr);
        vm.Debug.WatchExpression = "";
        await vm.RefreshAllWatchesAsync();
    }

    private async void OnRefreshWatchesClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (DataContext is MainViewModel vm)
        {
            await vm.RefreshAllWatchesAsync();
        }
    }

    private void OnRemoveWatchClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && sender is Control { DataContext: WatchItemViewModel item })
        {
            vm.Debug.RemoveWatch(item);
        }
    }

    private void OnClearDebugConsoleClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (DataContext is MainViewModel vm)
        {
            vm.Debug.DebugConsoleText = "";
        }
    }

    private async void OnReplInputKeyDown(object? sender, KeyEventArgs e)
    {
        _ = sender;
        if (DataContext is not MainViewModel vm) return;
        if (e.Key == Key.Up)
        {
            e.Handled = true;
            if (vm.Debug.ReplHistory.NavigateUp() is { } prev)
            {
                vm.Debug.DebugReplInput = prev;
            }
        }
        else if (e.Key == Key.Down)
        {
            e.Handled = true;
            if (vm.Debug.ReplHistory.NavigateDown() is { } next)
            {
                vm.Debug.DebugReplInput = next;
            }
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await vm.EvaluateDebugReplAsync();
        }
    }

    private async void OnEvaluateReplClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (DataContext is MainViewModel vm)
        {
            await vm.EvaluateDebugReplAsync();
        }
    }

    private async void OnIlFrameJumpClicked(object? sender, RoutedEventArgs e)
    {
        _ = e;
        if (DataContext is MainViewModel vm && sender is Control { DataContext: IlExceptionFrame frame })
        {
            await vm.JumpToSourceAsync(frame.FilePath, frame.Line, frame.Column);
        }
    }

    private async void OnIlFrameDebugWithVmClicked(object? sender, RoutedEventArgs e)
    {
        _ = e;
        if (DataContext is MainViewModel vm && sender is Control { DataContext: IlExceptionFrame frame })
        {
            await vm.DebugIlExceptionWithVmAsync(frame);
        }
    }
}
