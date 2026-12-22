using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Old8Lang.Ide.Views.Shell;

public partial class WelcomeTabView : UserControl
{
    public event EventHandler<RoutedEventArgs>? OpenFileRequested;
    public event EventHandler<RoutedEventArgs>? OpenFolderRequested;

    public WelcomeTabView()
    {
        InitializeComponent();
    }

    private void OnWelcomeOpenFileClicked(object? sender, RoutedEventArgs e)
        => OpenFileRequested?.Invoke(sender, e);

    private void OnWelcomeOpenFolderClicked(object? sender, RoutedEventArgs e)
        => OpenFolderRequested?.Invoke(sender, e);
}
