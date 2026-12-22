using Avalonia;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Services;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    public IReadOnlyList<(int Offset, string Label)> GetDebugInlineHintsForFile(string? filePath)
        => DebugSession.GetInlineHintsForFile(filePath);

    public void InvalidateDebugInlineHintsForFile(string filePath)
    {
        if (DebugSession.InvalidateInlineHintsForFile(filePath))
        {
            EditorDecorationsChanged?.Invoke();
        }
    }

    // ==================== 语言服务命令 (E01-E12) ====================

    private Task<DocumentFormatService.SaveFormatOutcome> PrepareSaveFormattingAsync(DocumentTabViewModel tab) =>
        _documentFormatService.PrepareSaveFormattingAsync(tab);

    [RelayCommand]
    public Task FormatActiveDocumentAsync() => _documentFormatService.FormatActiveDocumentAsync();

    [RelayCommand]
    public async Task SearchInProjectAsync()
    {
        SearchMatches.Clear();
        if (string.IsNullOrWhiteSpace(SearchQuery)) return;
        var results = await _workspaceService.SearchTextAsync(SearchQuery);
        foreach (var r in results) SearchMatches.Add(r);
        StatusBarMessage = $"搜索 “{SearchQuery}” 找到 {SearchMatches.Count} 处匹配";
    }

    [RelayCommand]
    public async Task SearchWorkspaceSymbolsAsync()
    {
        WorkspaceSymbols.Clear();
        if (!_lspClient.IsRunning || string.IsNullOrWhiteSpace(WorkspaceSymbolQuery)) return;
        var results = await _lspClient.RequestWorkspaceSymbolsAsync(WorkspaceSymbolQuery);
        foreach (var r in results) WorkspaceSymbols.Add(r);
    }

    [RelayCommand]
    public Task RefreshWorkspaceIndexStatusAsync() => _workspaceIndexStatusService.RefreshWorkspaceIndexStatusAsync();

    [RelayCommand]
    public Task ShowWorkspaceIndexStatusAsync() => _workspaceIndexStatusService.ShowWorkspaceIndexStatusAsync();

    [RelayCommand]
    public Task ContinueWorkspaceIndexAsync() => _workspaceIndexStatusService.ContinueWorkspaceIndexAsync();

    [RelayCommand]
    public Task RebuildWorkspaceIndexAsync() => _workspaceIndexStatusService.RebuildWorkspaceIndexAsync();

    [RelayCommand]
    public Task RestartLspAsync() => CreateLanguageServiceLifecycleService().RestartLspAsync();

    [RelayCommand]
    public Task RestartWorkerAsync() => CreateLanguageServiceLifecycleService().RestartWorkerAsync();

    private LanguageServiceLifecycleService CreateLanguageServiceLifecycleService() =>
        new(_lspClient, _lspDocumentSession, _workspaceService, _workerClient, this);

    [RelayCommand]
    public void ToggleFormMode()
    {
        if (ActiveTab is { IsFormAvailable: true } tab)
        {
            tab.IsFormMode = !tab.IsFormMode;
        }
    }

    [RelayCommand]
    public void ToggleTheme()
    {
        if (Application.Current is null) return;
        ThemePreference = Application.Current.ActualThemeVariant == ThemeVariant.Dark
            ? UiThemePreference.Light
            : UiThemePreference.Dark;
    }

    public async Task<IReadOnlyList<LspCompletionItem>> RequestCompletionAsync(
        int line,
        int character,
        int triggerKind = 1,
        string? triggerCharacter = null,
        CancellationToken ct = default)
        => (await RequestCompletionListAsync(
            line, character, triggerKind, triggerCharacter, ct)).Items;

    public async Task<LspCompletionList> RequestCompletionListAsync(
        int line,
        int character,
        int triggerKind = 1,
        string? triggerCharacter = null,
        CancellationToken ct = default)
    {
        var outcome = await RequestCompletionOutcomeAsync(line, character, triggerKind, triggerCharacter, ct);
        return new LspCompletionList(outcome.Items, outcome.IsIncomplete);
    }


    string IWorkspaceIndexStatusHost.WorkspaceIndexStatusText
    {
        get => WorkspaceIndexStatusText;
        set => WorkspaceIndexStatusText = value;
    }

    string IWorkspaceIndexStatusHost.WorkspaceIndexDetailText
    {
        get => _workspaceIndexDetailText;
        set => _workspaceIndexDetailText = value;
    }

    bool IWorkspaceIndexStatusHost.WorkspaceIndexIncomplete
    {
        get => _workspaceIndexIncomplete;
        set => _workspaceIndexIncomplete = value;
    }

    string IWorkspaceIndexStatusHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    void IWorkspaceIndexStatusHost.AppendBuildLog(string line) => AppendBuildLog(line);

    void IWorkspaceIndexStatusHost.RefreshSettingsWorkspaceIndexStatus() =>
        Settings.RefreshWorkspaceIndexStatusText();

    void IWorkspaceIndexStatusHost.NotifyServiceHealthTooltipChanged() =>
        OnPropertyChanged(nameof(ServiceHealthTooltip));

    IdeSettings IFormattedDocumentHost.CurrentSettings => CurrentSettings;

    bool IFormattedDocumentHost.IsLspRequestAvailable => IsLspRequestAvailable;

    IReadOnlyCollection<DocumentTabViewModel> IFormattedDocumentHost.OpenTabs => OpenTabs;

    DocumentTabViewModel? IFormattedDocumentHost.ActiveTab => ActiveTab;

    string IFormattedDocumentHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    void IFormattedDocumentHost.AppendBuildLog(string line) => AppendBuildLog(line);

    void IFormattedDocumentHost.OnActiveDocumentTextChanged(DocumentTabViewModel tab) => OnActiveDocumentTextChanged(tab);

    void IFormattedDocumentHost.RefreshLocalDocumentState(DocumentTabViewModel tab) => RefreshLocalDocumentState(tab);

    void IFormattedDocumentHost.NotifyFormattingStarted(DocumentTabViewModel tab) => FormattingStarted?.Invoke(tab);

    void IFormattedDocumentHost.NotifyFormattingApplied(DocumentTabViewModel tab) => FormattingApplied?.Invoke(tab);

    IReadOnlyList<DocumentTabViewModel> ILanguageServiceLifecycleHost.OpenTabs => OpenTabs;

    DocumentTabViewModel? ILanguageServiceLifecycleHost.ActiveTab => ActiveTab;

    string ILanguageServiceLifecycleHost.LspStatusText
    {
        get => LspStatusText;
        set => LspStatusText = value;
    }

    string ILanguageServiceLifecycleHost.WorkerStatusText
    {
        get => WorkerStatusText;
        set => WorkerStatusText = value;
    }

    void ILanguageServiceLifecycleHost.OnLspStopped() => OnLspStopped();

    Task ILanguageServiceLifecycleHost.PushProjectConfigurationAsync() => PushProjectConfigurationAsync();

    Task ILanguageServiceLifecycleHost.RefreshDocumentDecorationsAsync(DocumentTabViewModel tab) =>
        RefreshDocumentDecorationsAsync(tab);

    void ILanguageServiceLifecycleHost.AppendBuildLog(string line) => AppendBuildLog(line);
} 
