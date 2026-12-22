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
        InlineModeAndEnvPanel.IsVisible = !useOverflow;
        InlineDebugButton.IsVisible = !useOverflow;
        WorkspaceTitleText.MaxWidth = useOverflow ? 110 : 160;
        RunTargetSelector.Width = useOverflow ? 120 : 136;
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

        var hint = (DataContext as ViewModels.MainViewModel)?.RightInspectorTooltip
                   ?? "显示/隐藏右侧检查器";
        ToolTip.SetTip(RightInspectorToggle,
            collapsed ? "右侧检查器因窗口过窄临时收起" : hint);
    }

    private void OnOpenFileClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        OpenFileRequested?.Invoke(this, e);
    }

    private void OnOpenFolderClicked(object? sender, RoutedEventArgs e) => OpenFolderRequested?.Invoke(this, e);

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e) => TitleBarDragRequested?.Invoke(this, e);

    private void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e) => TitleBarDoubleTapRequested?.Invoke(this, e);
}
