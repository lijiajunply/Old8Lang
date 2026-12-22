using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.ViewModels;

/// <summary>设置中心快捷键预设应用、速查表重建与预设差异摘要辅助。</summary>
internal static class SettingsShortcutCoordinator
{
    internal static void ApplyShortcutPreset(SettingsViewModel vm)
    {
        var target = vm.SelectedShortcutPresetChoice.Value;
        if (target == vm.AppliedShortcutPreset)
        {
            vm.ClearPendingShortcutPresetDiff();
            return;
        }

        vm.SuppressApply = true;
        try
        {
            vm.AppliedShortcutPreset = target;
        }
        finally
        {
            vm.SuppressApply = false;
        }

        vm.ClearPendingShortcutPresetDiff();
        vm.RefreshShortcutReference();
        vm.ApplyCurrentSettings();
        vm.RaisePropertyChanged(nameof(vm.AppliedShortcutPresetDisplay));
        vm.RaisePropertyChanged(nameof(vm.ShortcutPresetHintText));
        vm.StatusMessage = $"已应用 {ShortcutBindingTable.GetPresetDisplayName(target)} 快捷键预设并保存";
    }

    internal static void CancelShortcutPreset(SettingsViewModel vm)
    {
        vm.SuppressApply = true;
        try
        {
            vm.SelectedShortcutPresetChoice = vm.ShortcutPresetChoices.First(c => c.Value == vm.AppliedShortcutPreset);
        }
        finally
        {
            vm.SuppressApply = false;
        }

        vm.ClearPendingShortcutPresetDiff();
        vm.StatusMessage = "已取消切换快捷键预设";
    }

    /// <summary>
    /// 重建快捷键速查表：包含当前预设与平台下的主键/别名/作用域/平台别名/禁用原因，
    /// 未绑定命令也保留（可在命令面板执行），并支持按动作名或按键反查。
    /// </summary>

    internal static void RefreshShortcutReference(SettingsViewModel vm)
    {
        vm.AllShortcuts.Clear();
        var table = ShortcutBindingTable.Default;
        var ctx = vm.ContextProvider() with
        {
            ShortcutPreset = vm.AppliedShortcutPreset,
            Platform = vm.Platform,
            IsMacOs = vm.Platform == IdePlatform.MacOs
        };
        var syntheticBound = table.GetBindingsForCommand(
            ShortcutBindingTable.DebugStartOrContinueCommandId, vm.AppliedShortcutPreset, vm.Platform).Count > 0;

        foreach (var command in vm.CommandRegistry.Commands)
        {
            if (syntheticBound &&
                command.Id is IdeCommandRegistry.DebugStart or IdeCommandRegistry.DebugContinue)
            {
                if (command.Id == IdeCommandRegistry.DebugStart)
                {
                    var resolved = ctx.CanDebugContinue ? IdeCommandRegistry.DebugContinue : IdeCommandRegistry.DebugStart;
                    var availability = vm.CommandRegistry.Evaluate(resolved, ctx);
                    var hint = table.GetHint(
                        ShortcutBindingTable.DebugStartOrContinueCommandId, vm.AppliedShortcutPreset, vm.Platform);
                    var displays = table.GetBindingDisplays(
                        ShortcutBindingTable.DebugStartOrContinueCommandId, vm.AppliedShortcutPreset, vm.Platform);
                    var primary = displays.FirstOrDefault(d => d.IsPrimary) ?? displays.FirstOrDefault();
                    vm.AllShortcuts.Add(new ShortcutReferenceItem(
                        "调试",
                        "启动或继续调试（按调试状态选择启动或继续）",
                        string.IsNullOrWhiteSpace(hint) ? "未绑定（可在命令面板执行）" : hint,
                        primary?.ScopeDisplay ?? "全局",
                        table.GetPlatformAliasText(
                            ShortcutBindingTable.DebugStartOrContinueCommandId, vm.AppliedShortcutPreset, vm.Platform),
                        availability.CanExecute ? null : availability.DisabledReason,
                        ShortcutBindingTable.DebugStartOrContinueCommandId,
                        !string.IsNullOrWhiteSpace(hint),
                        primary?.Stage ?? 1));
                }

                continue;
            }

            var displaysForCommand = table.GetBindingDisplays(command.Id, vm.AppliedShortcutPreset, vm.Platform);
            var hintForCommand = table.GetHint(command.Id, vm.AppliedShortcutPreset, vm.Platform);
            var primaryDisplay = displaysForCommand.FirstOrDefault(d => d.IsPrimary) ?? displaysForCommand.FirstOrDefault();
            var bound = !string.IsNullOrWhiteSpace(hintForCommand);
            var availabilityForCommand = vm.CommandRegistry.Evaluate(command.Id, ctx);
            vm.AllShortcuts.Add(new ShortcutReferenceItem(
                command.Category,
                command.Title,
                bound ? hintForCommand! : "未绑定（可在命令面板执行）",
                primaryDisplay?.ScopeDisplay ??
                (table.GetIntendedScope(command.Id) == ShortcutScope.Editor ? "编辑器" : "全局"),
                table.GetPlatformAliasText(command.Id, vm.AppliedShortcutPreset, vm.Platform),
                availabilityForCommand.CanExecute ? null : availabilityForCommand.DisabledReason,
                command.Id,
                bound,
                primaryDisplay?.Stage ?? 0));
        }

        vm.RefreshSearchFilter();
    }

    internal static void BuildShortcutPresetDiff(SettingsViewModel vm, ShortcutPreset target)
    {
        var changes = ShortcutBindingTable.Default.DiffPresets(
            vm.AppliedShortcutPreset,
            target,
            vm.Platform,
            id => vm.CommandRegistry.Find(id)?.Title ?? id);
        vm.ShortcutPresetChanges.Clear();
        foreach (var change in changes)
        {
            vm.ShortcutPresetChanges.Add(change);
        }

        vm.RaisePropertyChanged(nameof(vm.HasShortcutPresetChanges));
        var targetName = ShortcutBindingTable.GetPresetDisplayName(target);
        if (changes.Count == 0)
        {
            vm.ShortcutPresetDiffSummary = $"切换到 {targetName} 不会改变任何现有按键的用途。";
        }
        else
        {
            var changed = changes.Count(c => c.Kind == ShortcutPresetChangeKind.Changed);
            var added = changes.Count(c => c.Kind == ShortcutPresetChangeKind.Added);
            var removed = changes.Count(c => c.Kind == ShortcutPresetChangeKind.Removed);
            var parts = new List<string>(3);
            if (changed > 0) parts.Add($"改变用途 {changed} 个");
            if (added > 0) parts.Add($"新增 {added} 个");
            if (removed > 0) parts.Add($"移除 {removed} 个");
            vm.ShortcutPresetDiffSummary = $"切换到 {targetName} 将{string.Join("、", parts)}；请确认后应用。";
        }

        vm.HasPendingShortcutPresetChange = true;
        vm.StatusMessage = "请查看按键差异后点击「应用切换」；取消可保持当前预设";
    }
}
