using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Old8Lang.Ide.Services;

namespace Old8Lang.Ide.Views.Dialogs;

/// <summary>
/// 通用文本输入对话框帮助类（新建文件/目录、重命名等交互复用），统一走应用内 JetBrains New UI 模态浮层。
/// </summary>
internal static class InputPromptDialogHelper
{
    public static async Task ShowAsync(
        Window owner,
        string title,
        string subtitle,
        string initialValue,
        string placeholder,
        string confirmLabel,
        bool selectStemOnly,
        Func<string, Task> onConfirmAsync)
    {
        if (owner is not MainWindow mainWindow)
        {
            return;
        }

        await mainWindow.ModalService.ShowModalAsync<bool>(title, close =>
        {
            var inputBox = new TextBox
            {
                Text = initialValue,
                PlaceholderText = placeholder,
                FontSize = 13
            };

            var errorText = new TextBlock
            {
                FontSize = 12,
                Foreground = ThemeResourceResolver.ResolveBrush("Status.Error", "#F75464", owner),
                TextWrapping = TextWrapping.Wrap,
                IsVisible = false
            };

            var cancelBtn = new Button { Content = "取消" };
            cancelBtn.Classes.Add("xcode-subtle-btn");

            var confirmBtn = new Button { Content = confirmLabel };
            confirmBtn.Classes.Add("xcode-accent-btn");

            async Task TrySubmitAsync()
            {
                var value = inputBox.Text?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(value))
                {
                    errorText.Text = "名称不能为空。";
                    errorText.IsVisible = true;
                    return;
                }

                try
                {
                    await onConfirmAsync(value);
                    close(true);
                }
                catch (Exception ex) when (ex is ObjectDisposedException or AggregateException or InvalidOperationException or IOException or System.Net.Sockets.SocketException or OperationCanceledException)
                {
                    errorText.Text = ex.Message;
                    errorText.IsVisible = true;
                }
            }

            cancelBtn.Click += (_, _) => close(false);
            confirmBtn.Click += async (_, _) => await TrySubmitAsync();
            inputBox.KeyDown += async (_, args) =>
            {
                if (args.Key == Key.Enter)
                {
                    args.Handled = true;
                    await TrySubmitAsync();
                }
                else if (args.Key == Key.Escape)
                {
                    args.Handled = true;
                    close(false);
                }
            };

            inputBox.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                inputBox.Focus();
                if (!string.IsNullOrEmpty(initialValue))
                {
                    var selectEnd = selectStemOnly
                        ? Path.GetFileNameWithoutExtension(initialValue).Length
                        : initialValue.Length;
                    if (selectEnd <= 0) selectEnd = initialValue.Length;
                    inputBox.SelectionStart = 0;
                    inputBox.SelectionEnd = selectEnd;
                }
            });

            return new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock
                    {
                        Text = subtitle,
                        FontSize = 12,
                        Foreground = ThemeResourceResolver.ResolveBrush("Text.Muted", "#747882", owner),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    },
                    inputBox,
                    errorText,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancelBtn, confirmBtn }
                    }
                }
            };
        }, width: 420);
    }
}
