using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

/// <summary>Partial implementation split from SettingsViewModel.</summary>
public sealed partial class SettingsViewModel
{

    public void LoadFrom(IdeSettings settings)
    {
        var normalized = settings.Normalize();
        _suppressApply = true;
        try
        {
            SelectedThemeChoice = ThemeChoices.First(c => c.Value == normalized.Appearance.Theme);
            SelectedDensityChoice = DensityChoices.First(c => c.Value == normalized.Appearance.Density);
            UseIslandsLayout = normalized.Appearance.UseIslandsLayout;
            HighContrast = normalized.Appearance.HighContrast;
            EnableWindowTransparency = normalized.Appearance.EnableWindowTransparency;
            SelectedMotionChoice = MotionChoices.First(c => c.Value == normalized.Appearance.Motion);

            EditorFontFamily = normalized.Editor.FontFamily;
            EditorFontSize = normalized.Editor.FontSize;
            EditorTabSize = normalized.Editor.TabSize;
            ConvertTabsToSpaces = normalized.Editor.ConvertTabsToSpaces;
            WordWrap = normalized.Editor.WordWrap;
            ShowLineNumbers = normalized.Editor.ShowLineNumbers;
            ShowWhitespace = normalized.Editor.ShowWhitespace;
            FormatOnSave = normalized.Editor.FormatOnSave;
            CompletionHistory = normalized.Editor.CompletionHistory;
            ParameterHints = normalized.Editor.ParameterHints;
            InferredTypeHints = normalized.Editor.InferredTypeHints;
            CodeLensReferences = normalized.Editor.CodeLensReferences;
            DocumentHighlights = normalized.Editor.DocumentHighlights;
            Folding = normalized.Editor.Folding;
            DocumentLinks = normalized.Editor.DocumentLinks;
            SemanticTokens = normalized.Editor.SemanticTokens;
            DiagnosticsLevel = normalized.Editor.DiagnosticsLevel;
            _diagnosticRules = new Dictionary<string, string>(
                normalized.Editor.DiagnosticRules, StringComparer.OrdinalIgnoreCase);

            DoubleShiftSearchEnabled = normalized.Navigation.DoubleShiftSearchEnabled;
            DoubleShiftWindowMs = normalized.Navigation.DoubleShiftWindowMs;
            _appliedShortcutPreset = normalized.Navigation.ShortcutPreset;
            SelectedShortcutPresetChoice = ShortcutPresetChoices.First(c => c.Value == _appliedShortcutPreset);
            ClearPendingShortcutPresetDiff();

            DefaultExecutionMode = normalized.Run.DefaultExecutionMode;
            DefaultPreprocessorSymbolsText = string.Join(";", normalized.Run.DefaultPreprocessorSymbols);
            AutoSaveBeforeRun = normalized.Run.AutoSaveBeforeRun;
            FocusOutputOnRun = normalized.Run.FocusOutputOnRun;

            DefaultDebugMode = normalized.Debug.DefaultDebugMode;
            StopOnEntry = normalized.Debug.StopOnEntry;
            DefaultRemoteHost = normalized.Debug.DefaultRemoteHost;
            DefaultRemotePort = normalized.Debug.DefaultRemotePort;

            LspTraceEnabled = normalized.Services.LspTraceEnabled;
            ToolCliPath = normalized.Services.CliPath;
            ToolLspPath = normalized.Services.LspPath;
            ToolWorkerPath = normalized.Services.WorkerPath;
            ToolRepositoryRoot = normalized.Services.RepositoryRoot;
        }
        finally
        {
            _suppressApply = false;
        }
    }

    public IdeSettings ToSettings() => new IdeSettings
    {
        Appearance = new AppearanceSettings
        {
            Theme = SelectedThemeChoice?.Value ?? UiThemePreference.System,
            Density = SelectedDensityChoice?.Value ?? UiDensity.Standard,
            UseIslandsLayout = UseIslandsLayout,
            HighContrast = HighContrast,
            EnableWindowTransparency = EnableWindowTransparency,
            Motion = SelectedMotionChoice?.Value ?? UiMotionPreference.System
        },
        Editor = new EditorSettings
        {
            FontFamily = EditorFontFamily,
            FontSize = EditorFontSize,
            TabSize = EditorTabSize,
            ConvertTabsToSpaces = ConvertTabsToSpaces,
            WordWrap = WordWrap,
            ShowLineNumbers = ShowLineNumbers,
            ShowWhitespace = ShowWhitespace,
            FormatOnSave = FormatOnSave,
            CompletionHistory = CompletionHistory,
            ParameterHints = ParameterHints,
            InferredTypeHints = InferredTypeHints,
            CodeLensReferences = CodeLensReferences,
            DocumentHighlights = DocumentHighlights,
            Folding = Folding,
            DocumentLinks = DocumentLinks,
            SemanticTokens = SemanticTokens,
            DiagnosticsLevel = DiagnosticsLevel,
            DiagnosticRules = new Dictionary<string, string>(_diagnosticRules, StringComparer.OrdinalIgnoreCase)
        },
        Navigation = new NavigationSettings
        {
            DoubleShiftSearchEnabled = DoubleShiftSearchEnabled,
            DoubleShiftWindowMs = DoubleShiftWindowMs,
            ShortcutPreset = _appliedShortcutPreset
        },
        Run = new RunSettings
        {
            DefaultExecutionMode = DefaultExecutionMode,
            DefaultPreprocessorSymbols = ParseSymbols(DefaultPreprocessorSymbolsText),
            AutoSaveBeforeRun = AutoSaveBeforeRun,
            FocusOutputOnRun = FocusOutputOnRun
        },
        Debug = new DebugSettings
        {
            DefaultDebugMode = DefaultDebugMode,
            StopOnEntry = StopOnEntry,
            DefaultRemoteHost = DefaultRemoteHost,
            DefaultRemotePort = DefaultRemotePort
        },
        Services = new ServicesSettings
        {
            LspTraceEnabled = LspTraceEnabled,
            CliPath = ToolCliPath,
            LspPath = ToolLspPath,
            WorkerPath = ToolWorkerPath,
            RepositoryRoot = ToolRepositoryRoot
        }
    }.Normalize();

    public void Open(string? categoryId = null)
    {
        StatusMessage = "";
        SearchQuery = "";
        if (!string.IsNullOrWhiteSpace(categoryId) &&
            SettingsSearchIndex.Categories.Any(c => c.Id == categoryId))
        {
            SelectedCategoryId = categoryId;
        }

        // 打开设置时刷新按键速查（含真实可用性与禁用原因、按动作名/按键查找）
        RefreshShortcutReference();
        IsOpen = true;
        Opened?.Invoke();
    }

    [RelayCommand]
    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        Closed?.Invoke();
    }

    [RelayCommand]
    public void SelectCategory(string categoryId)
    {
        if (SettingsSearchIndex.Categories.Any(c => c.Id == categoryId))
        {
            SelectedCategoryId = categoryId;
        }
    }

    [RelayCommand]
    public void ResetCurrentCategory()
    {
        var defaults = IdeSettings.CreateDefault();
        var current = ToSettings();
        switch (SelectedCategoryId)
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

        LoadFrom(current);
        ApplyCurrentSettings();
        StatusMessage = $"已恢复「{CurrentCategoryTitle}」默认设置";
    }

    [RelayCommand]
    public void ResetAllSettings()
    {
        var defaults = IdeSettings.CreateDefault();
        LoadFrom(defaults);
        ApplyCurrentSettings();
        StatusMessage = "已恢复全部默认设置";
    }

    /// <summary>
    /// 应用待切换的快捷键预设（切换前已在设置页列出将改变用途/新增/移除的键）。
    /// 立即生效、写回用户设置，并刷新快捷键速查表。
    /// </summary>
    [RelayCommand]
    public void ApplyShortcutPreset()
    {
        var target = SelectedShortcutPresetChoice?.Value ?? ShortcutPreset.VSCode;
        if (target == _appliedShortcutPreset)
        {
            ClearPendingShortcutPresetDiff();
            return;
        }

        _suppressApply = true;
        try
        {
            _appliedShortcutPreset = target;
        }
        finally
        {
            _suppressApply = false;
        }

        ClearPendingShortcutPresetDiff();
        RefreshShortcutReference();
        ApplyCurrentSettings();
        OnPropertyChanged(nameof(AppliedShortcutPresetDisplay));
        OnPropertyChanged(nameof(ShortcutPresetHintText));
        StatusMessage = $"已应用 {ShortcutBindingTable.GetPresetDisplayName(target)} 快捷键预设并保存";
    }

    [RelayCommand]
    public void CancelShortcutPreset()
    {
        _suppressApply = true;
        try
        {
            SelectedShortcutPresetChoice = ShortcutPresetChoices.First(c => c.Value == _appliedShortcutPreset);
        }
        finally
        {
            _suppressApply = false;
        }

        ClearPendingShortcutPresetDiff();
        StatusMessage = "已取消切换快捷键预设";
    }

    [RelayCommand]
    public void ResetLayout()
    {
        _onResetLayout();
        StatusMessage = "已恢复默认面板布局";
    }

    [RelayCommand]
    public async Task RestartLspAsync()
    {
        await _onRestartLsp();
        StatusMessage = "已触发重启 LSP 语言服务器";
    }

    [RelayCommand]
    public async Task RestartWorkerAsync()
    {
        await _onRestartWorker();
        StatusMessage = "已触发重启 Worker 构建进程";
    }

    public void RefreshWorkspaceIndexStatusText()
    {
        WorkspaceIndexStatusText = _indexStatusProvider?.Invoke() ?? "索引: 未连接";
    }

    [RelayCommand]
    public async Task ContinueWorkspaceIndexAsync()
    {
        if (_onContinueIndex is null)
        {
            return;
        }

        await _onContinueIndex();
        RefreshWorkspaceIndexStatusText();
        StatusMessage = "已请求继续索引工作区";
    }

    [RelayCommand]
    public async Task RebuildWorkspaceIndexAsync()
    {
        if (_onRebuildIndex is null)
        {
            return;
        }

        await _onRebuildIndex();
        RefreshWorkspaceIndexStatusText();
        StatusMessage = "已请求重建工作区索引";
    }

    partial void OnSearchQueryChanged(string value) => RefreshSearchFilter();

    partial void OnSelectedCategoryIdChanged(string value)
    {
        OnPropertyChanged(nameof(IsAppearanceSelected));
        OnPropertyChanged(nameof(IsEditorSelected));
        OnPropertyChanged(nameof(IsNavigationSelected));
        OnPropertyChanged(nameof(IsRunSelected));
        OnPropertyChanged(nameof(IsDebugSelected));
        OnPropertyChanged(nameof(IsServicesSelected));
        OnPropertyChanged(nameof(CurrentCategoryTitle));
        OnPropertyChanged(nameof(CurrentCategorySubtitle));
    }

    partial void OnHasPendingShortcutPresetChangeChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowNavShortcutPreset));
        OnPropertyChanged(nameof(ShowShortcutPresetDiff));
    }

    partial void OnSelectedShortcutPresetChoiceChanged(SettingsChoice<ShortcutPreset> value)
    {
        if (_suppressApply) return;
        var target = value?.Value ?? ShortcutPreset.VSCode;
        if (target == _appliedShortcutPreset)
        {
            ClearPendingShortcutPresetDiff();
            return;
        }

        BuildShortcutPresetDiff(target);
    }

    // 即时生效回调
    partial void OnSelectedThemeChoiceChanged(SettingsChoice<UiThemePreference> value) => ApplyCurrentSettings();
    partial void OnSelectedDensityChoiceChanged(SettingsChoice<UiDensity> value) => ApplyCurrentSettings();
    partial void OnUseIslandsLayoutChanged(bool value) => ApplyCurrentSettings();
    partial void OnHighContrastChanged(bool value) => ApplyCurrentSettings();
    partial void OnEnableWindowTransparencyChanged(bool value) => ApplyCurrentSettings();
    partial void OnSelectedMotionChoiceChanged(SettingsChoice<UiMotionPreference> value) => ApplyCurrentSettings();
    partial void OnEditorFontFamilyChanged(string value) => ApplyCurrentSettings();
    partial void OnEditorFontSizeChanged(double value) => ApplyCurrentSettings();
    partial void OnEditorTabSizeChanged(int value) => ApplyCurrentSettings();
    partial void OnConvertTabsToSpacesChanged(bool value) => ApplyCurrentSettings();
    partial void OnWordWrapChanged(bool value) => ApplyCurrentSettings();
    partial void OnShowLineNumbersChanged(bool value) => ApplyCurrentSettings();
    partial void OnShowWhitespaceChanged(bool value) => ApplyCurrentSettings();
    partial void OnFormatOnSaveChanged(bool value) => ApplyCurrentSettings();
    partial void OnCompletionHistoryChanged(bool value) => ApplyCurrentSettings();
    partial void OnParameterHintsChanged(bool value) => ApplyCurrentSettings();
    partial void OnInferredTypeHintsChanged(bool value) => ApplyCurrentSettings();
    partial void OnCodeLensReferencesChanged(bool value) => ApplyCurrentSettings();
    partial void OnDocumentHighlightsChanged(bool value) => ApplyCurrentSettings();
    partial void OnFoldingChanged(bool value) => ApplyCurrentSettings();
    partial void OnDocumentLinksChanged(bool value) => ApplyCurrentSettings();
    partial void OnSemanticTokensChanged(bool value) => ApplyCurrentSettings();
    partial void OnDiagnosticsLevelChanged(string value) => ApplyCurrentSettings();
    partial void OnDoubleShiftSearchEnabledChanged(bool value) => ApplyCurrentSettings();
    partial void OnDoubleShiftWindowMsChanged(int value) => ApplyCurrentSettings();
    partial void OnDefaultExecutionModeChanged(ExecutionMode value) => ApplyCurrentSettings();
    partial void OnDefaultPreprocessorSymbolsTextChanged(string value) => ApplyCurrentSettings();
    partial void OnAutoSaveBeforeRunChanged(bool value) => ApplyCurrentSettings();
    partial void OnFocusOutputOnRunChanged(bool value) => ApplyCurrentSettings();
    partial void OnDefaultDebugModeChanged(ExecutionMode value) => ApplyCurrentSettings();
    partial void OnStopOnEntryChanged(bool value) => ApplyCurrentSettings();
    partial void OnDefaultRemoteHostChanged(string value) => ApplyCurrentSettings();
    partial void OnDefaultRemotePortChanged(int value) => ApplyCurrentSettings();
    partial void OnLspTraceEnabledChanged(bool value) => ApplyCurrentSettings();
    partial void OnToolCliPathChanged(string value) => ApplyCurrentSettings();
    partial void OnToolLspPathChanged(string value) => ApplyCurrentSettings();
    partial void OnToolWorkerPathChanged(string value) => ApplyCurrentSettings();
    partial void OnToolRepositoryRootChanged(string value) => ApplyCurrentSettings();

    private void ApplyCurrentSettings()
    {
        if (_suppressApply) return;
        _onSettingsChanged(ToSettings());
    }

    /// <summary>
    /// 重建快捷键速查表：包含当前预设与平台下的主键/别名/作用域/平台别名/禁用原因，
    /// 未绑定命令也保留（可在命令面板执行），并支持按动作名或按键反查。
    /// </summary>
    public void RefreshShortcutReference()
    {
        _allShortcuts.Clear();
        var table = ShortcutBindingTable.Default;
        var ctx = _contextProvider() with
        {
            ShortcutPreset = _appliedShortcutPreset,
            Platform = _platform,
            IsMacOs = _platform == IdePlatform.MacOs
        };
        var syntheticBound = table.GetBindingsForCommand(
            ShortcutBindingTable.DebugStartOrContinueCommandId, _appliedShortcutPreset, _platform).Count > 0;

        foreach (var command in _commandRegistry.Commands)
        {
            if (syntheticBound &&
                command.Id is IdeCommandRegistry.DebugStart or IdeCommandRegistry.DebugContinue)
            {
                if (command.Id == IdeCommandRegistry.DebugStart)
                {
                    var resolved = ctx.CanDebugContinue ? IdeCommandRegistry.DebugContinue : IdeCommandRegistry.DebugStart;
                    var availability = _commandRegistry.Evaluate(resolved, ctx);
                    var hint = table.GetHint(
                        ShortcutBindingTable.DebugStartOrContinueCommandId, _appliedShortcutPreset, _platform);
                    var displays = table.GetBindingDisplays(
                        ShortcutBindingTable.DebugStartOrContinueCommandId, _appliedShortcutPreset, _platform);
                    var primary = displays.FirstOrDefault(d => d.IsPrimary) ?? displays.FirstOrDefault();
                    _allShortcuts.Add(new ShortcutReferenceItem(
                        "调试",
                        "启动或继续调试（按调试状态选择启动或继续）",
                        string.IsNullOrWhiteSpace(hint) ? "未绑定（可在命令面板执行）" : hint,
                        primary?.ScopeDisplay ?? "全局",
                        table.GetPlatformAliasText(
                            ShortcutBindingTable.DebugStartOrContinueCommandId, _appliedShortcutPreset, _platform),
                        availability.CanExecute ? null : availability.DisabledReason,
                        ShortcutBindingTable.DebugStartOrContinueCommandId,
                        !string.IsNullOrWhiteSpace(hint),
                        primary?.Stage ?? 1));
                }

                continue;
            }

            var displaysForCommand = table.GetBindingDisplays(command.Id, _appliedShortcutPreset, _platform);
            var hintForCommand = table.GetHint(command.Id, _appliedShortcutPreset, _platform);
            var primaryDisplay = displaysForCommand.FirstOrDefault(d => d.IsPrimary) ?? displaysForCommand.FirstOrDefault();
            var bound = !string.IsNullOrWhiteSpace(hintForCommand);
            var availabilityForCommand = _commandRegistry.Evaluate(command.Id, ctx);
            _allShortcuts.Add(new ShortcutReferenceItem(
                command.Category,
                command.Title,
                bound ? hintForCommand! : "未绑定（可在命令面板执行）",
                primaryDisplay?.ScopeDisplay ??
                (table.GetIntendedScope(command.Id) == ShortcutScope.Editor ? "编辑器" : "全局"),
                table.GetPlatformAliasText(command.Id, _appliedShortcutPreset, _platform),
                availabilityForCommand.CanExecute ? null : availabilityForCommand.DisabledReason,
                command.Id,
                bound,
                primaryDisplay?.Stage ?? 0));
        }

        RefreshSearchFilter();
    }

    private void BuildShortcutPresetDiff(ShortcutPreset target)
    {
        var changes = ShortcutBindingTable.Default.DiffPresets(
            _appliedShortcutPreset,
            target,
            _platform,
            id => _commandRegistry.Find(id)?.Title ?? id);
        ShortcutPresetChanges.Clear();
        foreach (var change in changes)
        {
            ShortcutPresetChanges.Add(change);
        }

        OnPropertyChanged(nameof(HasShortcutPresetChanges));
        var targetName = ShortcutBindingTable.GetPresetDisplayName(target);
        if (changes.Count == 0)
        {
            ShortcutPresetDiffSummary = $"切换到 {targetName} 不会改变任何现有按键的用途。";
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
            ShortcutPresetDiffSummary = $"切换到 {targetName} 将{string.Join("、", parts)}；请确认后应用。";
        }

        HasPendingShortcutPresetChange = true;
        StatusMessage = "请查看按键差异后点击「应用切换」；取消可保持当前预设";
    }
}
