using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Old8Lang.Ide.Core.Workspace;

namespace Old8Lang.Ide.Views;

partial class MainWindow
{
    private async Task PromptDeleteNodeAsync(FileTreeNode node)
    {
        if (_vm is null || _vm.IsWorkspaceRoot(node.FullPath)) return;

        var kindLabel = node.IsDirectory ? "目录及其所有子项" : "文件";
        var confirmed = await ShowConfirmDialogAsync(
            title: node.IsDirectory ? "删除目录" : "删除文件",
            message: $"确定要删除{kindLabel} “{node.Name}” 吗？\n路径：{_vm.GetRelativePath(node.FullPath)}\n\n此操作将直接从磁盘移除，无法撤销。",
            confirmLabel: "删除");

        if (!confirmed) return;

        try
        {
            await _vm.DeleteWorkspaceNodeAsync(node.FullPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
        {
            _vm.StatusBarMessage = $"删除失败：{ex.Message}";
        }
    }

    private async Task ShowInputPromptDialogAsync(
        string title,
        string subtitle,
        string initialValue,
        string placeholder,
        string confirmLabel,
        bool selectStemOnly,
        Func<string, Task> onConfirmAsync)
    {
        var inputBox = new TextBox
        {
            Text = initialValue,
            PlaceholderText = placeholder,
            FontSize = 13
        };

        var errorText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = Application.Current?.FindResource("Status.Error") as IBrush ?? Brushes.IndianRed,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };

        var cancelBtn = new Button { Content = "取消" };
        cancelBtn.Classes.Add("xcode-subtle-btn");

        var confirmBtn = new Button { Content = confirmLabel };
        confirmBtn.Classes.Add("xcode-accent-btn");
        confirmBtn.Classes.Add("edge-dialog-corner");

        var buttonRow = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancelBtn, confirmBtn }
        };

        var contentStack = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(18, 16),
            Children =
            {
                new TextBlock
                {
                    Text = title,
                    FontSize = 14,
                    FontWeight = FontWeight.SemiBold
                },
                new TextBlock
                {
                    Text = subtitle,
                    FontSize = 11.5,
                    Foreground = Application.Current?.FindResource("Text.Muted") as IBrush ?? Brushes.Gray,
                    TextTrimming = TextTrimming.CharacterEllipsis
                },
                inputBox,
                errorText,
                buttonRow
            }
        };

        var dialog = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = Application.Current?.FindResource("Surface.Popup") as IBrush ?? Background,
            Content = contentStack
        };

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
                dialog.Close();
            }
            catch (Exception ex) when (ex is ObjectDisposedException or AggregateException or InvalidOperationException or IOException or System.Net.Sockets.SocketException or OperationCanceledException) {
                errorText.Text = ex.Message;
                errorText.IsVisible = true;
            }
        }

        cancelBtn.Click += (_, _) => dialog.Close();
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
                dialog.Close();
            }
        };

        dialog.Opened += (_, _) =>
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
        };

        await dialog.ShowDialog(this);
    }

}
