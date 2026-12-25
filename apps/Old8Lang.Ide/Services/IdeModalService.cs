using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Ursa.Controls;

namespace Old8Lang.Ide.Services;

/// <summary>
/// 统一应用内浮层对话框与非阻断通知服务（基于 JetBrains New UI 视觉与 Ursa NotificationManager）。
/// 替代所有裸 C# new Window 弹窗，保证深/浅/高对比度主题与键盘焦点一致。
/// </summary>
public sealed class IdeModalService
{
    private readonly Grid _overlayHost;
    private readonly Ursa.Controls.WindowNotificationManager _notifications;

    public IdeModalService(TopLevel topLevel, Grid overlayHost)
    {
        _overlayHost = overlayHost;
        _notifications = new Ursa.Controls.WindowNotificationManager(topLevel)
        {
            Position = NotificationPosition.BottomRight,
            MaxItems = 4
        };
    }

    public bool HasActiveModal => _overlayHost.Children.Count > 0;

    public void Notify(string title, string message, NotificationType type = NotificationType.Information)
    {
        _notifications.Show(new Ursa.Controls.Notification(title, message), type);
    }

    /// <summary>在窗口内以居中模态浮层显示自定义内容，直到 close(result) 被调用或按 Esc 关闭。</summary>
    public async Task<T?> ShowModalAsync<T>(
        string title,
        Func<Action<T?>, Control> contentFactory,
        double width = 460,
        double maxHeight = 620)
    {
        var tcs = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Border? backdrop = null;

        void Close(T? result)
        {
            if (backdrop is not null)
            {
                _overlayHost.Children.Remove(backdrop);
                backdrop = null;
            }

            if (_overlayHost.Children.Count == 0)
            {
                _overlayHost.IsVisible = false;
            }

            tcs.TrySetResult(result);
        }

        var body = contentFactory(Close);

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(0, 0, 0, 10)
        };
        header.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = ThemeResourceResolver.ResolveBrush("Text.Primary", "#DFE1E5", _overlayHost),
            VerticalAlignment = VerticalAlignment.Center
        });

        var closeBtn = new Button
        {
            Content = "✕",
            MinWidth = 24,
            MinHeight = 24,
            Padding = new Thickness(4, 2)
        };
        closeBtn.Classes.Add("xcode-tab-close");
        closeBtn.Click += (_, _) => Close(default);
        Grid.SetColumn(closeBtn, 1);
        header.Children.Add(closeBtn);

        var container = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        container.Children.Add(header);
        container.Children.Add(body);

        var card = new Border
        {
            Width = width,
            MaxHeight = maxHeight,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(18, 16),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Background = ThemeResourceResolver.ResolveBrush("Surface.Popup", "#2B2D30", _overlayHost),
            BorderBrush = ThemeResourceResolver.ResolveBrush("Border.Popup", "#3E4148", _overlayHost),
            BoxShadow = new BoxShadows(new BoxShadow
            {
                OffsetY = 10,
                Blur = 28,
                Color = Color.Parse("#66000000")
            }),
            Child = container
        };

        backdrop = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#66000000")),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = card
        };

        backdrop.PointerPressed += (_, e) =>
        {
            if (Equals(e.Source, backdrop))
            {
                Close(default);
            }
        };

        backdrop.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close(default);
            }
        };

        _overlayHost.IsVisible = true;
        _overlayHost.Children.Add(backdrop);
        card.Focusable = true;
        card.Focus();

        return await tcs.Task;
    }

    public async Task<bool> ShowConfirmAsync(string title, string message, string confirmLabel = "确认", string cancelLabel = "取消",
        bool confirmIsDefault = true)
    {
        var result = await ShowModalAsync<bool>(title, close =>
        {
            var cancelBtn = new Button { Content = cancelLabel, MinWidth = 76, IsDefault = !confirmIsDefault };
            cancelBtn.Classes.Add("xcode-subtle-btn");
            cancelBtn.Click += (_, _) => close(false);

            var confirmBtn = new Button { Content = confirmLabel, MinWidth = 88, IsDefault = confirmIsDefault };
            confirmBtn.Classes.Add("xcode-accent-btn");
            confirmBtn.Click += (_, _) => close(true);

            return new StackPanel
            {
                Spacing = 14,
                Children =
                {
                    new TextBlock
                    {
                        Text = message,
                        FontSize = 13,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = ThemeResourceResolver.ResolveBrush("Text.Secondary", "#9DA0A8", _overlayHost)
                    },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancelBtn, confirmBtn }
                    }
                }
            };
        }, width: 440);

        return result;
    }
}
