using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Views.Shell;

public partial class UnifiedSearchOverlay : UserControl
{
    public UnifiedSearchOverlay()
    {
        InitializeComponent();
    }

    public void FocusInput(bool allowTranslation = true)
    {
        PlayOpenTransition(allowTranslation);
        Dispatcher.UIThread.Post(() =>
        {
            SearchInputBox.Focus();
            SearchInputBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void PlayOpenTransition(bool allowTranslation)
    {
        if (!allowTranslation)
        {
            DialogSurface.Transitions = null;
            DialogSurface.Opacity = 1;
            DialogSurface.RenderTransform = null;
            return;
        }

        DialogSurface.Transitions = null;
        DialogSurface.Opacity = 0;
        DialogSurface.RenderTransform = new TranslateTransform(0, 6);

        Dispatcher.UIThread.Post(() =>
        {
            DialogSurface.Transitions =
            [
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(140),
                    Easing = new CubicEaseOut()
                },
                new TransformOperationsTransition
                {
                    Property = RenderTransformProperty,
                    Duration = TimeSpan.FromMilliseconds(140),
                    Easing = new CubicEaseOut()
                }
            ];
            DialogSurface.Opacity = 1;
            DialogSurface.RenderTransform = new TranslateTransform(0, 0);
        }, DispatcherPriority.Render);
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is UnifiedSearchViewModel vm)
        {
            vm.CancelAndClose();
            e.Handled = true;
        }
    }

    private async void OnSearchInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not UnifiedSearchViewModel vm) return;

        switch (e.Key)
        {
            case Key.Down:
                vm.MoveSelection(1);
                ScrollSelectedIntoView(vm);
                e.Handled = true;
                break;
            case Key.Up:
                vm.MoveSelection(-1);
                ScrollSelectedIntoView(vm);
                e.Handled = true;
                break;
            case Key.Tab:
                vm.CycleScope(reverse: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                e.Handled = true;
                break;
            case Key.Enter:
                e.Handled = true;
                await vm.AcceptItemAsync();
                break;
            case Key.Escape:
                vm.CancelAndClose();
                e.Handled = true;
                break;
        }
    }

    private async void OnResultsKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not UnifiedSearchViewModel vm) return;

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await vm.AcceptItemAsync();
        }
        else if (e.Key == Key.Escape)
        {
            vm.CancelAndClose();
            e.Handled = true;
        }
    }

    private async void OnResultDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not UnifiedSearchViewModel vm) return;
        if (ResultsListBox.SelectedItem is UnifiedSearchItem item)
        {
            await vm.AcceptItemAsync(item);
        }
    }

    private void ScrollSelectedIntoView(UnifiedSearchViewModel vm)
    {
        if (vm.SelectedItem is { } item)
        {
            ResultsListBox.ScrollIntoView(item);
        }
    }
}
