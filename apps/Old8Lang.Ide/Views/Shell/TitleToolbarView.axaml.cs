using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Old8Lang.Ide.Views.Shell;

public partial class TitleToolbarView : UserControl
{
    public event EventHandler<RoutedEventArgs>? OpenFileRequested;
    public event EventHandler<RoutedEventArgs>? OpenFolderRequested;
    public event EventHandler<PointerPressedEventArgs>? TitleBarDragRequested;
    public event EventHandler<TappedEventArgs>? TitleBarDoubleTapRequested;

    public TitleToolbarView()
    {
        InitializeComponent();
    }

    public void SetTrafficLightSpacerWidth(double width) => TrafficLightSpacer.Width = width;

    public void SetOverflow(bool useOverflow)
    {
        SecondaryToolbarActions.IsVisible = !useOverflow;
        ToolbarOverflowButton.IsVisible = useOverflow;
    }

    public void SetRightInspectorTemporarilyCollapsed(bool collapsed)
    {
        if (collapsed)
        {
            RightInspectorToggle.Classes.Add("temporarily-collapsed");
        }
        else
        {
            RightInspectorToggle.Classes.Remove("temporarily-collapsed");
        }

        ToolTip.SetTip(RightInspectorToggle,
            collapsed ? "右侧检查器因窗口过窄临时收起" : "显示/隐藏右侧检查器 (Cmd+Alt+0)");
    }

    private void OnOpenFileClicked(object? sender, RoutedEventArgs e) => OpenFileRequested?.Invoke(this, e);

    private void OnOpenFolderClicked(object? sender, RoutedEventArgs e) => OpenFolderRequested?.Invoke(this, e);

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e) => TitleBarDragRequested?.Invoke(this, e);

    private void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e) => TitleBarDoubleTapRequested?.Invoke(this, e);
}
