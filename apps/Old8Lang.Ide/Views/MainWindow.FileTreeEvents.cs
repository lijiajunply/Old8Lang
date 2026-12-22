using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Ide.Views.Dialogs;

namespace Old8Lang.Ide.Views;

partial class MainWindow
{
    private async void OnOpenFileClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "打开 Old8Lang 文件",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Old8Lang 源码") { Patterns = ["*.old8", "*.ol"] },
                new FilePickerFileType("所有文件") { Patterns = ["*"] }
            ]
        });

        foreach (var f in files)
        {
            var path = f.TryGetLocalPath();
            if (!string.IsNullOrEmpty(path))
            {
                await _vm.OpenFileAsync(path);
            }
        }
    }

    private async void OnOpenFolderClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "打开 Old8Lang 项目或文件夹",
            AllowMultiple = false
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await _vm.OpenFolderAsync(path);
        }
    }

    private async void OnExportO8cClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出 VM 字节码 (.o8c)",
            SuggestedFileName = "output.o8c",
            DefaultExtension = "o8c"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await _vm.ExportO8cAsync(path);
        }
    }

    private async void OnExportIlTextClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        var text = _vm.Artifact.ExportIlAsText();
        if (string.IsNullOrEmpty(text)) return;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出 IL 反汇编文本",
            SuggestedFileName = "disassembly.il.txt",
            DefaultExtension = "txt"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await File.WriteAllTextAsync(path, text);
            _vm.StatusBarMessage = $"已导出 IL 文本：{path}";
        }
    }

    private async void OnExportIlJsonClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        var json = _vm.Artifact.ExportIlAsJson();
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出 IL 结构化 JSON",
            SuggestedFileName = "disassembly.il.json",
            DefaultExtension = "json"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await File.WriteAllTextAsync(path, json);
            _vm.StatusBarMessage = $"已导出 IL JSON：{path}";
        }
    }

    private async void OnTabBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm is null) return;
        if (e.GetCurrentPoint(OpenTabsListBox).Properties.PointerUpdateKind != PointerUpdateKind.MiddleButtonPressed)
        {
            return;
        }

        if (e.Source is Visual source)
        {
            var listBoxItem = source.FindAncestorOfType<ListBoxItem>(includeSelf: true);
            if (listBoxItem?.DataContext is DocumentTabViewModel tab)
            {
                e.Handled = true;
                await _vm.CloseTabAsync(tab);
            }
        }
    }

    private void OnTabBarPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        _ = sender;
        var scrollViewer = OpenTabsListBox.FindDescendantOfType<ScrollViewer>();
        if (scrollViewer is not null)
        {
            // 仅允许水平滚动：将纵向滚轮映射为横向滚动，彻底阻止标签栏上下滑动
            var deltaX = Math.Abs(e.Delta.X) > 0.001 ? e.Delta.X : e.Delta.Y;
            if (Math.Abs(deltaX) > 0.001)
            {
                var nextX = Math.Clamp(
                    scrollViewer.Offset.X - deltaX * 48,
                    0,
                    Math.Max(0, scrollViewer.Extent.Width - scrollViewer.Viewport.Width));
                scrollViewer.Offset = new Vector(nextX, 0);
            }
        }

        e.Handled = true;
    }

    private async void OnFileTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        _ = e;
        if (_vm is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is FileTreeNode { IsDirectory: false } node)
        {
            await _vm.OpenFileAsync(node.FullPath);
        }
    }

    private void OnFileTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint(ProjectFileTree).Properties;
        if (props.PointerUpdateKind != PointerUpdateKind.RightButtonPressed)
        {
            return;
        }

        if (e.Source is Visual source)
        {
            var treeItem = source.FindAncestorOfType<TreeViewItem>(includeSelf: true);
            if (treeItem?.DataContext is FileTreeNode node)
            {
                _contextMenuTargetNode = node;
                ProjectFileTree.SelectedItem = node;
                return;
            }
        }

        _contextMenuTargetNode = null;
    }

    private void OnFileTreeContextMenuOpening(object? sender, CancelEventArgs e)
    {
        _ = sender;
        if (_vm is null)
        {
            e.Cancel = true;
            return;
        }

        var node = _contextMenuTargetNode;
        var hasWorkspace = !string.IsNullOrWhiteSpace(_vm.WorkspaceRootDirectory);
        if (node is null && !hasWorkspace)
        {
            e.Cancel = true;
            return;
        }

        var isFile = node is { IsDirectory: false };
        var isOld8File = isFile && DocumentClassifier.IsOld8Source(node!.FullPath);
        var isRoot = node is not null && _vm.IsWorkspaceRoot(node.FullPath);

        FileTreeMenuNew.IsEnabled = node is not null || hasWorkspace;
        FileTreeMenuOpen.IsVisible = isFile;
        FileTreeMenuRun.IsVisible = isOld8File;

        var canModify = node is not null && !isRoot;
        FileTreeMenuEditSep.IsVisible = node is not null;
        FileTreeMenuRename.IsVisible = node is not null;
        FileTreeMenuRename.IsEnabled = canModify;
        FileTreeMenuDelete.IsVisible = node is not null;
        FileTreeMenuDelete.IsEnabled = canModify;

        FileTreeMenuCopySep.IsVisible = node is not null || hasWorkspace;
        FileTreeMenuCopyPath.IsVisible = node is not null || hasWorkspace;
        FileTreeMenuReveal.IsVisible = node is not null || hasWorkspace;
        FileTreeMenuReveal.Header = OperatingSystem.IsMacOS()
            ? "在访达中显示"
            : OperatingSystem.IsWindows()
                ? "在文件资源管理器中显示"
                : "在文件管理器中显示";
    }

    private async void OnFileTreeKeyDown(object? sender, KeyEventArgs e)
    {
        _ = sender;
        if (_vm is null || ProjectFileTree.SelectedItem is not FileTreeNode node) return;

        if (e.Key == Key.F2 && !_vm.IsWorkspaceRoot(node.FullPath))
        {
            e.Handled = true;
            await PromptRenameNodeAsync(node);
        }
        else if (e.Key is Key.Delete or Key.Back && e.KeyModifiers == KeyModifiers.None && !_vm.IsWorkspaceRoot(node.FullPath))
        {
            e.Handled = true;
            await PromptDeleteNodeAsync(node);
        }
        else if (e.Key == Key.Enter && !node.IsDirectory)
        {
            e.Handled = true;
            await _vm.OpenFileAsync(node.FullPath);
        }
    }

    private string? ResolveTargetDirectoryForNewItem(bool preferSelectedNode)
    {
        if (_vm is null) return null;
        var node = preferSelectedNode
            ? _contextMenuTargetNode ?? ProjectFileTree.SelectedItem as FileTreeNode
            : ProjectFileTree.SelectedItem as FileTreeNode;

        if (node is not null)
        {
            return node.IsDirectory
                ? node.FullPath
                : Path.GetDirectoryName(node.FullPath);
        }

        return _vm.WorkspaceRootDirectory;
    }

    private async void OnFileTreeToolbarNewOld8FileClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        await PromptCreateFileAsync(ResolveTargetDirectoryForNewItem(preferSelectedNode: false), autoAppendOld8: true);
    }

    private async void OnFileTreeToolbarNewFolderClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        await PromptCreateDirectoryAsync(ResolveTargetDirectoryForNewItem(preferSelectedNode: false));
    }

    private async void OnFileTreeNewOld8FileClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        await PromptCreateFileAsync(ResolveTargetDirectoryForNewItem(preferSelectedNode: true), autoAppendOld8: true);
    }

    private async void OnFileTreeNewPlainFileClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        await PromptCreateFileAsync(ResolveTargetDirectoryForNewItem(preferSelectedNode: true), autoAppendOld8: false);
    }

    private async void OnFileTreeNewFolderClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        await PromptCreateDirectoryAsync(ResolveTargetDirectoryForNewItem(preferSelectedNode: true));
    }

    private async void OnFileTreeOpenClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null || _contextMenuTargetNode is not { IsDirectory: false } node) return;
        await _vm.OpenFileAsync(node.FullPath);
    }

    private async void OnFileTreeRunClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null || _contextMenuTargetNode is not { IsDirectory: false } node) return;
        await _vm.RunFileAsync(node.FullPath);
    }

    private async void OnFileTreeRenameClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_contextMenuTargetNode is { } node)
        {
            await PromptRenameNodeAsync(node);
        }
    }

    private async void OnFileTreeDeleteClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_contextMenuTargetNode is { } node)
        {
            await PromptDeleteNodeAsync(node);
        }
    }

    private async void OnFileTreeCopyAbsolutePathClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        var path = _contextMenuTargetNode?.FullPath ?? _vm.WorkspaceRootDirectory;
        if (string.IsNullOrWhiteSpace(path) || Clipboard is null) return;
        await Clipboard.SetTextAsync(path);
        _vm.StatusBarMessage = $"已复制绝对路径：{path}";
    }

    private async void OnFileTreeCopyRelativePathClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        var path = _contextMenuTargetNode?.FullPath ?? _vm.WorkspaceRootDirectory;
        if (string.IsNullOrWhiteSpace(path) || Clipboard is null) return;
        var rel = _vm.GetRelativePath(path);
        await Clipboard.SetTextAsync(rel);
        _vm.StatusBarMessage = $"已复制相对路径：{rel}";
    }

    private async void OnFileTreeCopyNameClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        var path = _contextMenuTargetNode?.FullPath ?? _vm.WorkspaceRootDirectory;
        if (string.IsNullOrWhiteSpace(path) || Clipboard is null) return;
        var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        await Clipboard.SetTextAsync(name);
        _vm.StatusBarMessage = $"已复制名称：{name}";
    }

    private void OnFileTreeRevealInOsClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        var target = _contextMenuTargetNode?.FullPath ?? _vm.WorkspaceRootDirectory;
        if (string.IsNullOrWhiteSpace(target)) return;

        try
        {
            if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo("open", $"-R \"{target}\"") { UseShellExecute = false });
            }
            else if (OperatingSystem.IsWindows())
            {
                var args = File.Exists(target) ? $"/select,\"{target}\"" : $"\"{target}\"";
                Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = false });
            }
            else
            {
                var dir = File.Exists(target) ? Path.GetDirectoryName(target) ?? target : target;
                Process.Start(new ProcessStartInfo("xdg-open", $"\"{dir}\"") { UseShellExecute = false });
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or ObjectDisposedException) {
            _vm.StatusBarMessage = $"无法在系统文件管理器中打开：{ex.Message}";
        }
    }

    private void OnFileTreeCollapseAllClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        foreach (var item in ProjectFileTree.GetVisualDescendants().OfType<TreeViewItem>())
        {
            item.IsExpanded = false;
        }
    }

    private async Task PromptCreateFileAsync(string? targetDirectory, bool autoAppendOld8)
    {
        if (_vm is null) return;
        if (string.IsNullOrWhiteSpace(targetDirectory))
        {
            _vm.StatusBarMessage = "请先打开一个项目或文件夹再新建文件。";
            return;
        }

        var relDir = _vm.GetRelativePath(targetDirectory);
        var title = autoAppendOld8 ? "新建 Old8Lang 文件" : "新建文件";
        var placeholder = autoAppendOld8 ? "例如 helper.old8 或 utils/math（自动补全 .old8）" : "例如 README.md 或 config.json";

        await InputPromptDialogHelper.ShowAsync(
            this,
            title: title,
            subtitle: $"目标目录：{relDir}",
            initialValue: string.Empty,
            placeholder: placeholder,
            confirmLabel: "创建",
            selectStemOnly: false,
            onConfirmAsync: async input =>
            {
                await _vm.CreateFileInWorkspaceAsync(targetDirectory, input, autoAppendOld8Extension: autoAppendOld8);
            });
    }

    private async Task PromptCreateDirectoryAsync(string? targetDirectory)
    {
        if (_vm is null) return;
        if (string.IsNullOrWhiteSpace(targetDirectory))
        {
            _vm.StatusBarMessage = "请先打开一个项目或文件夹再新建目录。";
            return;
        }

        var relDir = _vm.GetRelativePath(targetDirectory);
        await InputPromptDialogHelper.ShowAsync(
            this,
            title: "新建目录",
            subtitle: $"目标目录：{relDir}",
            initialValue: string.Empty,
            placeholder: "例如 models 或 src/utils",
            confirmLabel: "创建",
            selectStemOnly: false,
            onConfirmAsync: input =>
            {
                _vm.CreateDirectoryInWorkspace(targetDirectory, input);
                return Task.CompletedTask;
            });
    }

    private async Task PromptRenameNodeAsync(FileTreeNode node)
    {
        if (_vm is null || _vm.IsWorkspaceRoot(node.FullPath)) return;

        await InputPromptDialogHelper.ShowAsync(
            this,
            title: node.IsDirectory ? "重命名目录" : "重命名文件",
            subtitle: $"当前路径：{_vm.GetRelativePath(node.FullPath)}",
            initialValue: node.Name,
            placeholder: "输入新名称...",
            confirmLabel: "重命名",
            selectStemOnly: !node.IsDirectory,
            onConfirmAsync: async input =>
            {
                await _vm.RenameWorkspaceNodeAsync(node.FullPath, input);
            });
    }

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
}
