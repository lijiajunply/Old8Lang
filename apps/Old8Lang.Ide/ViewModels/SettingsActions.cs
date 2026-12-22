using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.ViewModels;

/// <summary>设置中心命令动作：打开/关闭/分类选择、重置、重启服务、索引状态与索引操作。</summary>
internal static class SettingsActions
{
    internal static void Open(SettingsViewModel vm, string? categoryId = null)
    {
        vm.StatusMessage = "";
        vm.SearchQuery = "";
        if (!string.IsNullOrWhiteSpace(categoryId) &&
            SettingsSearchIndex.Categories.Any(c => c.Id == categoryId))
        {
            vm.SelectedCategoryId = categoryId;
        }

        // 打开设置时刷新按键速查（含真实可用性与禁用原因、按动作名/按键查找）
        vm.RefreshShortcutReference();
        vm.IsOpen = true;
        vm.RaiseOpened();
    }

    internal static void Close(SettingsViewModel vm)
    {
        if (!vm.IsOpen) return;
        vm.IsOpen = false;
        vm.RaiseClosed();
    }

    internal static void SelectCategory(SettingsViewModel vm, string categoryId)
    {
        if (SettingsSearchIndex.Categories.Any(c => c.Id == categoryId))
        {
            vm.SelectedCategoryId = categoryId;
        }
    }

    internal static void ResetCurrentCategory(SettingsViewModel vm)
    {
        var defaults = IdeSettings.CreateDefault();
        var current = vm.ToSettings();
        switch (vm.SelectedCategoryId)
        {
            case SettingsSearchIndex.CategoryAppearance:
                current.Appearance = defaults.Appearance;
                break;
            case SettingsSearchIndex.CategoryEditor:
                current.Editor = defaults.Editor;
                break;
            case SettingsSearchIndex.CategoryNavigation:
                current.Navigation = defaults.Navigation;
                break;
            case SettingsSearchIndex.CategoryRun:
                current.Run = defaults.Run;
                break;
            case SettingsSearchIndex.CategoryDebug:
                current.Debug = defaults.Debug;
                break;
            case SettingsSearchIndex.CategoryServices:
                current.Services = defaults.Services;
                break;
        }

        vm.LoadFrom(current);
        vm.ApplyCurrentSettings();
        vm.StatusMessage = $"已恢复「{vm.CurrentCategoryTitle}」默认设置";
    }

    internal static void ResetAllSettings(SettingsViewModel vm)
    {
        var defaults = IdeSettings.CreateDefault();
        vm.LoadFrom(defaults);
        vm.ApplyCurrentSettings();
        vm.StatusMessage = "已恢复全部默认设置";
    }

    internal static void ResetLayout(SettingsViewModel vm)
    {
        vm.OnResetLayoutAction();
        vm.StatusMessage = "已恢复默认面板布局";
    }

    internal static async Task RestartLspAsync(SettingsViewModel vm)
    {
        await vm.OnRestartLspAsync();
        vm.StatusMessage = "已触发重启 LSP 语言服务器";
    }

    internal static async Task RestartWorkerAsync(SettingsViewModel vm)
    {
        await vm.OnRestartWorkerAsync();
        vm.StatusMessage = "已触发重启 Worker 构建进程";
    }

    internal static void RefreshWorkspaceIndexStatusText(SettingsViewModel vm)
    {
        vm.WorkspaceIndexStatusText = vm.IndexStatusProvider?.Invoke() ?? "索引: 未连接";
    }

    internal static async Task ContinueWorkspaceIndexAsync(SettingsViewModel vm)
    {
        if (vm.OnContinueIndexAsync is null)
        {
            return;
        }

        await vm.OnContinueIndexAsync();
        RefreshWorkspaceIndexStatusText(vm);
        vm.StatusMessage = "已请求继续索引工作区";
    }

    internal static async Task RebuildWorkspaceIndexAsync(SettingsViewModel vm)
    {
        if (vm.OnRebuildIndexAsync is null)
        {
            return;
        }

        await vm.OnRebuildIndexAsync();
        RefreshWorkspaceIndexStatusText(vm);
        vm.StatusMessage = "已请求重建工作区索引";
    }
}
