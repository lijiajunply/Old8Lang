using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.ViewModels;

/// <summary>设置中心搜索过滤与快捷键速查过滤辅助。</summary>
internal static class SettingsSearchFilterHelper
{
    internal static void ClearPendingShortcutPresetDiff(SettingsViewModel vm)
    {
        if (vm.ShortcutPresetChanges.Count > 0)
        {
            vm.ShortcutPresetChanges.Clear();
            vm.RaisePropertyChanged(nameof(vm.HasShortcutPresetChanges));
        }

        vm.HasPendingShortcutPresetChange = false;
        vm.ShortcutPresetDiffSummary = "";
        vm.RaisePropertyChanged(nameof(vm.ShowNavShortcutPreset));
        vm.RaisePropertyChanged(nameof(vm.ShowShortcutPresetDiff));
    }

    internal static bool MatchesShortcutItem(SettingsViewModel vm, ShortcutReferenceItem item, string token)
    {
        static bool Contains(string? text, string value) =>
            !string.IsNullOrEmpty(text) && text.Contains(value, StringComparison.OrdinalIgnoreCase);

        return Contains(item.Title, token) ||
               Contains(item.Shortcut, token) ||
               Contains(item.Category, token) ||
               Contains(item.ScopeDisplay, token) ||
               Contains(item.PlatformAliases, token) ||
               Contains(item.DisabledReason, token) ||
               Contains(item.CommandId, token);
    }

    internal static void RefreshSearchFilter(SettingsViewModel vm)
    {
        var query = vm.SearchQuery?.Trim() ?? "";
        var grouped = SettingsSearchIndex.SearchGrouped(query);
        vm.MatchedEntryIds = grouped.SelectMany(g => g.Entries).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);

        var tokens = query.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        vm.FilteredShortcuts.Clear();
        foreach (var item in vm.AllShortcuts)
        {
            if (tokens.Length == 0 || tokens.All(token => MatchesShortcutItem(vm, item, token)))
            {
                vm.FilteredShortcuts.Add(item);
            }
        }

        vm.HasAnySearchMatch = vm.MatchedEntryIds.Count > 0 || (vm.HasSearchQuery && vm.FilteredShortcuts.Count > 0);

        if (vm.HasSearchQuery && vm.HasAnySearchMatch && !HasCategoryMatch(vm, vm.SelectedCategoryId))
        {
            if (grouped.Count > 0)
            {
                vm.SelectedCategoryId = grouped[0].Category.Id;
            }
            else if (vm.FilteredShortcuts.Count > 0)
            {
                vm.SelectedCategoryId = SettingsSearchIndex.CategoryNavigation;
            }
        }

        vm.RaisePropertyChanged(nameof(vm.HasSearchQuery));
        vm.RaisePropertyChanged(nameof(vm.HasAnySearchMatch));
        vm.RaisePropertyChanged(nameof(vm.ShowEmptySearchState));
        vm.RaisePropertyChanged(nameof(vm.ShowCategoryAppearance));
        vm.RaisePropertyChanged(nameof(vm.ShowCategoryEditor));
        vm.RaisePropertyChanged(nameof(vm.ShowCategoryNavigation));
        vm.RaisePropertyChanged(nameof(vm.ShowCategoryRun));
        vm.RaisePropertyChanged(nameof(vm.ShowCategoryDebug));
        vm.RaisePropertyChanged(nameof(vm.ShowCategoryServices));

        vm.RaisePropertyChanged(nameof(vm.ShowAppearanceTheme));
        vm.RaisePropertyChanged(nameof(vm.ShowAppearanceDensity));
        vm.RaisePropertyChanged(nameof(vm.ShowAppearanceIslands));
        vm.RaisePropertyChanged(nameof(vm.ShowAppearanceMainCard));
        vm.RaisePropertyChanged(nameof(vm.ShowAppearanceHighContrast));
        vm.RaisePropertyChanged(nameof(vm.ShowAppearanceTransparency));
        vm.RaisePropertyChanged(nameof(vm.ShowAppearanceMotion));
        vm.RaisePropertyChanged(nameof(vm.ShowAppearanceResetLayout));
        vm.RaisePropertyChanged(nameof(vm.ShowAppearanceA11yCard));

        vm.RaisePropertyChanged(nameof(vm.ShowEditorFontFamily));
        vm.RaisePropertyChanged(nameof(vm.ShowEditorFontSize));
        vm.RaisePropertyChanged(nameof(vm.ShowEditorTabSize));
        vm.RaisePropertyChanged(nameof(vm.ShowEditorConvertTabs));
        vm.RaisePropertyChanged(nameof(vm.ShowEditorTypographyCard));
        vm.RaisePropertyChanged(nameof(vm.ShowEditorWordWrap));
        vm.RaisePropertyChanged(nameof(vm.ShowEditorLineNumbers));
        vm.RaisePropertyChanged(nameof(vm.ShowEditorWhitespace));
        vm.RaisePropertyChanged(nameof(vm.ShowEditorFormatOnSave));
        vm.RaisePropertyChanged(nameof(vm.ShowEditorBehaviorCard));

        vm.RaisePropertyChanged(nameof(vm.ShowNavDoubleShift));
        vm.RaisePropertyChanged(nameof(vm.ShowNavDoubleShiftWindow));
        vm.RaisePropertyChanged(nameof(vm.ShowNavDoubleShiftCard));
        vm.RaisePropertyChanged(nameof(vm.ShowNavShortcutPreset));
        vm.RaisePropertyChanged(nameof(vm.ShowShortcutPresetDiff));
        vm.RaisePropertyChanged(nameof(vm.HasShortcutPresetChanges));
        vm.RaisePropertyChanged(nameof(vm.AppliedShortcutPresetDisplay));
        vm.RaisePropertyChanged(nameof(vm.ShortcutPresetHintText));
        vm.RaisePropertyChanged(nameof(vm.ShowNavShortcuts));

        vm.RaisePropertyChanged(nameof(vm.ShowRunDefaultMode));
        vm.RaisePropertyChanged(nameof(vm.ShowRunPreprocessor));
        vm.RaisePropertyChanged(nameof(vm.ShowRunAutoSave));
        vm.RaisePropertyChanged(nameof(vm.ShowRunFocusOutput));

        vm.RaisePropertyChanged(nameof(vm.ShowDebugDefaultMode));
        vm.RaisePropertyChanged(nameof(vm.ShowDebugStopOnEntry));
        vm.RaisePropertyChanged(nameof(vm.ShowDebugRemoteAddress));

        vm.RaisePropertyChanged(nameof(vm.ShowServicesLspTrace));
        vm.RaisePropertyChanged(nameof(vm.ShowServicesActions));
        vm.RaisePropertyChanged(nameof(vm.ShowServicesToolPaths));
        vm.RaisePropertyChanged(nameof(vm.ShowServicesRepositoryRoot));
        vm.RaisePropertyChanged(nameof(vm.ShowServicesToolPathsCard));
    }

    internal static bool HasCategoryMatch(SettingsViewModel vm, string categoryId)
    {
        if (categoryId == SettingsSearchIndex.CategoryNavigation && vm.FilteredShortcuts.Count > 0 && vm.HasSearchQuery)
        {
            return true;
        }

        return SettingsSearchIndex.Entries.Any(e => e.CategoryId == categoryId && vm.MatchedEntryIds.Contains(e.Id));
    }

    internal static bool IsEntryVisible(SettingsViewModel vm, string entryId) => !vm.HasSearchQuery || vm.MatchedEntryIds.Contains(entryId);

    internal static List<string> ParseSymbols(SettingsViewModel vm, string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : [.. text.Split([';', ',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal)];
}
