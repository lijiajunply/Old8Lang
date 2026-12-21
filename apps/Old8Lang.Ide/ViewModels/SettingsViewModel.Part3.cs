using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

/// <summary>Partial implementation split from SettingsViewModel.</summary>
public sealed partial class SettingsViewModel
{

    private void ClearPendingShortcutPresetDiff()
    {
        if (ShortcutPresetChanges.Count > 0)
        {
            ShortcutPresetChanges.Clear();
            OnPropertyChanged(nameof(HasShortcutPresetChanges));
        }

        HasPendingShortcutPresetChange = false;
        ShortcutPresetDiffSummary = "";
        OnPropertyChanged(nameof(ShowNavShortcutPreset));
        OnPropertyChanged(nameof(ShowShortcutPresetDiff));
    }

    private static bool MatchesShortcutItem(ShortcutReferenceItem item, string token)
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

    private void RefreshSearchFilter()
    {
        var query = SearchQuery?.Trim() ?? "";
        var grouped = SettingsSearchIndex.SearchGrouped(query);
        _matchedEntryIds = grouped.SelectMany(g => g.Entries).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);

        var tokens = query.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        FilteredShortcuts.Clear();
        foreach (var item in _allShortcuts)
        {
            if (tokens.Length == 0 || tokens.All(token => MatchesShortcutItem(item, token)))
            {
                FilteredShortcuts.Add(item);
            }
        }

        HasAnySearchMatch = _matchedEntryIds.Count > 0 || (HasSearchQuery && FilteredShortcuts.Count > 0);

        if (HasSearchQuery && HasAnySearchMatch && !HasCategoryMatch(SelectedCategoryId))
        {
            if (grouped.Count > 0)
            {
                SelectedCategoryId = grouped[0].Category.Id;
            }
            else if (FilteredShortcuts.Count > 0)
            {
                SelectedCategoryId = SettingsSearchIndex.CategoryNavigation;
            }
        }

        OnPropertyChanged(nameof(HasSearchQuery));
        OnPropertyChanged(nameof(HasAnySearchMatch));
        OnPropertyChanged(nameof(ShowEmptySearchState));
        OnPropertyChanged(nameof(ShowCategoryAppearance));
        OnPropertyChanged(nameof(ShowCategoryEditor));
        OnPropertyChanged(nameof(ShowCategoryNavigation));
        OnPropertyChanged(nameof(ShowCategoryRun));
        OnPropertyChanged(nameof(ShowCategoryDebug));
        OnPropertyChanged(nameof(ShowCategoryServices));

        OnPropertyChanged(nameof(ShowAppearanceTheme));
        OnPropertyChanged(nameof(ShowAppearanceDensity));
        OnPropertyChanged(nameof(ShowAppearanceIslands));
        OnPropertyChanged(nameof(ShowAppearanceMainCard));
        OnPropertyChanged(nameof(ShowAppearanceHighContrast));
        OnPropertyChanged(nameof(ShowAppearanceTransparency));
        OnPropertyChanged(nameof(ShowAppearanceMotion));
        OnPropertyChanged(nameof(ShowAppearanceResetLayout));
        OnPropertyChanged(nameof(ShowAppearanceA11yCard));

        OnPropertyChanged(nameof(ShowEditorFontFamily));
        OnPropertyChanged(nameof(ShowEditorFontSize));
        OnPropertyChanged(nameof(ShowEditorTabSize));
        OnPropertyChanged(nameof(ShowEditorConvertTabs));
        OnPropertyChanged(nameof(ShowEditorTypographyCard));
        OnPropertyChanged(nameof(ShowEditorWordWrap));
        OnPropertyChanged(nameof(ShowEditorLineNumbers));
        OnPropertyChanged(nameof(ShowEditorWhitespace));
        OnPropertyChanged(nameof(ShowEditorFormatOnSave));
        OnPropertyChanged(nameof(ShowEditorBehaviorCard));

        OnPropertyChanged(nameof(ShowNavDoubleShift));
        OnPropertyChanged(nameof(ShowNavDoubleShiftWindow));
        OnPropertyChanged(nameof(ShowNavDoubleShiftCard));
        OnPropertyChanged(nameof(ShowNavShortcutPreset));
        OnPropertyChanged(nameof(ShowShortcutPresetDiff));
        OnPropertyChanged(nameof(HasShortcutPresetChanges));
        OnPropertyChanged(nameof(AppliedShortcutPresetDisplay));
        OnPropertyChanged(nameof(ShortcutPresetHintText));
        OnPropertyChanged(nameof(ShowNavShortcuts));

        OnPropertyChanged(nameof(ShowRunDefaultMode));
        OnPropertyChanged(nameof(ShowRunPreprocessor));
        OnPropertyChanged(nameof(ShowRunAutoSave));
        OnPropertyChanged(nameof(ShowRunFocusOutput));

        OnPropertyChanged(nameof(ShowDebugDefaultMode));
        OnPropertyChanged(nameof(ShowDebugStopOnEntry));
        OnPropertyChanged(nameof(ShowDebugRemoteAddress));

        OnPropertyChanged(nameof(ShowServicesLspTrace));
        OnPropertyChanged(nameof(ShowServicesActions));
        OnPropertyChanged(nameof(ShowServicesToolPaths));
        OnPropertyChanged(nameof(ShowServicesRepositoryRoot));
        OnPropertyChanged(nameof(ShowServicesToolPathsCard));
    }

    private bool HasCategoryMatch(string categoryId)
    {
        if (categoryId == SettingsSearchIndex.CategoryNavigation && FilteredShortcuts.Count > 0 && HasSearchQuery)
        {
            return true;
        }

        return SettingsSearchIndex.Entries.Any(e => e.CategoryId == categoryId && _matchedEntryIds.Contains(e.Id));
    }

    private bool IsEntryVisible(string entryId) => !HasSearchQuery || _matchedEntryIds.Contains(entryId);

    private static List<string> ParseSymbols(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : [.. text.Split([';', ',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal)];
}
