using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Views.Shell;

public partial class NewProjectOverlay : UserControl
{
    public NewProjectOverlay()
    {
        InitializeComponent();
    }

    public void FocusNameInput(bool allowTranslation = true)
    {
        PlayOpenTransition(allowTranslation);
        Dispatcher.UIThread.Post(() =>
        {
            ProjectNameBox.Focus();
            ProjectNameBox.SelectAll();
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
        if (DataContext is NewProjectViewModel vm)
        {
            vm.Close();
            e.Handled = true;
        }
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not NewProjectViewModel vm)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            vm.Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && vm.CanCreate)
        {
            vm.CreateProject();
            e.Handled = true;
        }
    }
}
