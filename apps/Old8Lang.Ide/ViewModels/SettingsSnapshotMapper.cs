using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.ViewModels;

/// <summary>设置快照映射：在 IdeSettings 与 SettingsViewModel 表单字段之间双向转换。</summary>
internal static class SettingsSnapshotMapper
{
    internal static void LoadFrom(SettingsViewModel vm, IdeSettings settings)
    {
        var normalized = settings.Normalize();
        vm.SuppressApply = true;
        try
        {
            vm.SelectedThemeChoice = vm.ThemeChoices.First(c => c.Value == normalized.Appearance.Theme);
            vm.SelectedDensityChoice = vm.DensityChoices.First(c => c.Value == normalized.Appearance.Density);
            vm.UseIslandsLayout = normalized.Appearance.UseIslandsLayout;
            vm.HighContrast = normalized.Appearance.HighContrast;
            vm.EnableWindowTransparency = normalized.Appearance.EnableWindowTransparency;
            vm.SelectedMotionChoice = vm.MotionChoices.First(c => c.Value == normalized.Appearance.Motion);

            vm.EditorFontFamily = normalized.Editor.FontFamily;
            vm.EditorFontSize = normalized.Editor.FontSize;
            vm.EditorTabSize = normalized.Editor.TabSize;
            vm.ConvertTabsToSpaces = normalized.Editor.ConvertTabsToSpaces;
            vm.WordWrap = normalized.Editor.WordWrap;
            vm.ShowLineNumbers = normalized.Editor.ShowLineNumbers;
            vm.ShowWhitespace = normalized.Editor.ShowWhitespace;
            vm.FormatOnSave = normalized.Editor.FormatOnSave;
            vm.CompletionHistory = normalized.Editor.CompletionHistory;
            vm.ParameterHints = normalized.Editor.ParameterHints;
            vm.InferredTypeHints = normalized.Editor.InferredTypeHints;
            vm.CodeLensReferences = normalized.Editor.CodeLensReferences;
            vm.DocumentHighlights = normalized.Editor.DocumentHighlights;
            vm.Folding = normalized.Editor.Folding;
            vm.DocumentLinks = normalized.Editor.DocumentLinks;
            vm.SemanticTokens = normalized.Editor.SemanticTokens;
            vm.DiagnosticsLevel = normalized.Editor.DiagnosticsLevel;
            vm.DiagnosticRules = new Dictionary<string, string>(
                normalized.Editor.DiagnosticRules, StringComparer.OrdinalIgnoreCase);

            vm.DoubleShiftSearchEnabled = normalized.Navigation.DoubleShiftSearchEnabled;
            vm.DoubleShiftWindowMs = normalized.Navigation.DoubleShiftWindowMs;
            vm.AppliedShortcutPreset = normalized.Navigation.ShortcutPreset;
            vm.SelectedShortcutPresetChoice = vm.ShortcutPresetChoices.First(c => c.Value == vm.AppliedShortcutPreset);
            vm.ClearPendingShortcutPresetDiff();

            vm.DefaultExecutionMode = normalized.Run.DefaultExecutionMode;
            vm.DefaultPreprocessorSymbolsText = string.Join(";", normalized.Run.DefaultPreprocessorSymbols);
            vm.AutoSaveBeforeRun = normalized.Run.AutoSaveBeforeRun;
            vm.FocusOutputOnRun = normalized.Run.FocusOutputOnRun;

            vm.DefaultDebugMode = normalized.Debug.DefaultDebugMode;
            vm.StopOnEntry = normalized.Debug.StopOnEntry;
            vm.DefaultRemoteHost = normalized.Debug.DefaultRemoteHost;
            vm.DefaultRemotePort = normalized.Debug.DefaultRemotePort;

            vm.LspTraceEnabled = normalized.Services.LspTraceEnabled;
            vm.ToolCliPath = normalized.Services.CliPath;
            vm.ToolLspPath = normalized.Services.LspPath;
            vm.ToolWorkerPath = normalized.Services.WorkerPath;
            vm.ToolRepositoryRoot = normalized.Services.RepositoryRoot;
        }
        finally
        {
            vm.SuppressApply = false;
        }
    }

    internal static IdeSettings ToSettings(SettingsViewModel vm) => new IdeSettings
    {
        Appearance = new AppearanceSettings
        {
            Theme = vm.SelectedThemeChoice?.Value ?? UiThemePreference.System,
            Density = vm.SelectedDensityChoice?.Value ?? UiDensity.Standard,
            UseIslandsLayout = vm.UseIslandsLayout,
            HighContrast = vm.HighContrast,
            EnableWindowTransparency = vm.EnableWindowTransparency,
            Motion = vm.SelectedMotionChoice?.Value ?? UiMotionPreference.System
        },
        Editor = new EditorSettings
        {
            FontFamily = vm.EditorFontFamily,
            FontSize = vm.EditorFontSize,
            TabSize = vm.EditorTabSize,
            ConvertTabsToSpaces = vm.ConvertTabsToSpaces,
            WordWrap = vm.WordWrap,
            ShowLineNumbers = vm.ShowLineNumbers,
            ShowWhitespace = vm.ShowWhitespace,
            FormatOnSave = vm.FormatOnSave,
            CompletionHistory = vm.CompletionHistory,
            ParameterHints = vm.ParameterHints,
            InferredTypeHints = vm.InferredTypeHints,
            CodeLensReferences = vm.CodeLensReferences,
            DocumentHighlights = vm.DocumentHighlights,
            Folding = vm.Folding,
            DocumentLinks = vm.DocumentLinks,
            SemanticTokens = vm.SemanticTokens,
            DiagnosticsLevel = vm.DiagnosticsLevel,
            DiagnosticRules = new Dictionary<string, string>(vm.DiagnosticRules, StringComparer.OrdinalIgnoreCase)
        },
        Navigation = new NavigationSettings
        {
            DoubleShiftSearchEnabled = vm.DoubleShiftSearchEnabled,
            DoubleShiftWindowMs = vm.DoubleShiftWindowMs,
            ShortcutPreset = vm.AppliedShortcutPreset
        },
        Run = new RunSettings
        {
            DefaultExecutionMode = vm.DefaultExecutionMode,
            DefaultPreprocessorSymbols = ParseSymbols(vm.DefaultPreprocessorSymbolsText),
            AutoSaveBeforeRun = vm.AutoSaveBeforeRun,
            FocusOutputOnRun = vm.FocusOutputOnRun
        },
        Debug = new DebugSettings
        {
            DefaultDebugMode = vm.DefaultDebugMode,
            StopOnEntry = vm.StopOnEntry,
            DefaultRemoteHost = vm.DefaultRemoteHost,
            DefaultRemotePort = vm.DefaultRemotePort
        },
        Services = new ServicesSettings
        {
            LspTraceEnabled = vm.LspTraceEnabled,
            CliPath = vm.ToolCliPath,
            LspPath = vm.ToolLspPath,
            WorkerPath = vm.ToolWorkerPath,
            RepositoryRoot = vm.ToolRepositoryRoot
        }
    }.Normalize();

    private static List<string> ParseSymbols(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : [.. text.Split([';', ',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal)];
}
