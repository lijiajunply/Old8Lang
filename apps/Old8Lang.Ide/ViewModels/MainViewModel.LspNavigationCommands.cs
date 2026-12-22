using Old8Lang.Ide.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Services;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    public Task<CompletionRequestOutcome> RequestCompletionOutcomeAsync(
        int line, int character, int triggerKind = 1, string? triggerCharacter = null, CancellationToken ct = default) =>
        _lspTextQueryService.RequestCompletionOutcomeAsync(line, character, triggerKind, triggerCharacter, ct);

    public Task<LspHoverResult?> RequestHoverAsync(int line, int character, CancellationToken ct = default) =>
        _lspTextQueryService.RequestHoverAsync(line, character, ct);

    public async Task<string?> RequestHoverTextAsync(int line, int character, CancellationToken ct = default)
    {
        var hover = await RequestHoverAsync(line, character, ct);
        return hover?.MarkdownContent;
    }

    public Task UpdateHoverAsync(int line, int character) => _lspTextQueryService.UpdateHoverAsync(line, character);

    public Task<LspSignatureHelpResult?> RequestSignatureHelpAsync(
        int line, int character, CancellationToken cancellationToken = default) =>
        _lspTextQueryService.RequestSignatureHelpAsync(line, character, cancellationToken);

    public void ApplySignatureHelp(LspSignatureHelpResult? result) => _lspTextQueryService.ApplySignatureHelp(result);

    public void ClearSignatureHelp() => ApplySignatureHelp(null);

    public Task GoToDefinitionAsync(int line, int character) =>
        _lspNavigationQueryService.GoToDefinitionAsync(line, character);

    public LspLocation? SymbolDeclaration { get; private set; }
    [ObservableProperty]
    public partial string ReferenceSummaryText { get; set; } = "";
    [ObservableProperty]
    public partial bool ReferencesIndexIncomplete { get; set; }
    [ObservableProperty]
    public partial int ReferenceTotalCount { get; set; }

    public Task FindReferencesAsync(int line, int character) =>
        _lspNavigationQueryService.FindReferencesAsync(line, character);

    [RelayCommand]
    public Task JumpToDeclarationAsync() => _lspNavigationQueryService.JumpToDeclarationAsync();

    public Task OpenReferenceAsync(ReferenceItemViewModel item) =>
        _lspNavigationQueryService.OpenReferenceAsync(item);

    private static NavigationSelection? CaptureTabSelection(DocumentTabViewModel tab)
        => tab.CaretLine > 0 && tab.CaretColumn > 0
            ? new NavigationSelection(tab.CaretLine, tab.CaretColumn, tab.CaretLine, tab.CaretColumn)
            : null;

    /// <summary>最近一次 ApplyWorkspaceEditSafelyAsync 的结构化结果，供状态展示与测试断言。</summary>
    public WorkspaceEditApplyResult? LastWorkspaceEditResult { get; private set; }

    public async Task<bool> ApplyWorkspaceEditSafelyAsync(LspWorkspaceEdit edit)
    {
        WorkspaceEditApplyResult result;
        try
        {
            var coordinator = new WorkspaceEditCoordinator(new WorkspaceEditDocumentBackend(this))
            {
                ConfirmPreviewAsync = ConfirmWorkspaceEditAsync
            };
            result = await coordinator.ApplyAsync(edit);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
        {
            var affected = edit.EffectiveDocumentChanges
                .Select(change => LspClient.FromDocumentUri(change.Uri))
                .ToList();
            result = WorkspaceEditApplyResult.Rejected(
                $"应用工作区编辑异常：{ex.Message}。已中止，请检查相关文件。",
                affectedFiles: affected);
        }

        LastWorkspaceEditResult = result;
        StatusBarMessage = result.Message;
        return result.Success;
    }

    public Task<IReadOnlyList<LspCodeAction>> RequestCodeActionsAsync(
        LspRange range,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? only = null) =>
        _lspTextQueryService.RequestCodeActionsAsync(range, cancellationToken, only);

    public Task<bool> RenameSymbolAsync(int line, int character, string newName) =>
        _lspNavigationQueryService.RenameSymbolAsync(line, character, newName);

    private DocumentTabViewModel? FindOpenTabByPath(string path) => DocumentTabs.FindByPath(path);

    DocumentTabViewModel? IWorkspaceEditDocumentHost.ActiveTab => ActiveTab;

    DocumentTabViewModel? IWorkspaceEditDocumentHost.FindOpenTabByPath(string path) => FindOpenTabByPath(path);

    void IWorkspaceEditDocumentHost.OnActiveDocumentTextChanged(DocumentTabViewModel tab) =>
        OnActiveDocumentTextChanged(tab);

    void IWorkspaceEditDocumentHost.RefreshLocalDocumentState(DocumentTabViewModel tab) =>
        RefreshLocalDocumentState(tab);

    DocumentTabViewModel? ILspTextQueryHost.ActiveTab => ActiveTab;

    bool ILspTextQueryHost.IsLspRequestAvailable => IsLspRequestAvailable;

    string ILspTextQueryHost.HoverInfoText
    {
        get => HoverInfoText;
        set => HoverInfoText = value;
    }

    string ILspTextQueryHost.SignatureHelpText
    {
        get => SignatureHelpText;
        set => SignatureHelpText = value;
    }

    string ILspTextQueryHost.SignatureHelpPrefix
    {
        get => SignatureHelpPrefix;
        set => SignatureHelpPrefix = value;
    }

    string ILspTextQueryHost.SignatureHelpActiveParameter
    {
        get => SignatureHelpActiveParameter;
        set => SignatureHelpActiveParameter = value;
    }

    string ILspTextQueryHost.SignatureHelpSuffix
    {
        get => SignatureHelpSuffix;
        set => SignatureHelpSuffix = value;
    }

    string ILspTextQueryHost.SignatureHelpParameterLabel
    {
        get => SignatureHelpParameterLabel;
        set => SignatureHelpParameterLabel = value;
    }

    string ILspTextQueryHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    (LspRequestTicket Ticket, CancellationToken Token) ILspTextQueryHost.BeginLspRequest(
        string feature, string filePath, int documentVersion) =>
        BeginLspRequest(feature, filePath, documentVersion);

    bool ILspTextQueryHost.IsLspRequestCurrent(LspRequestTicket ticket, string filePath, int currentDocumentVersion) =>
        IsLspRequestCurrent(ticket, filePath, currentDocumentVersion);

    void ILspTextQueryHost.CompleteLspRequest(LspRequestTicket ticket) => CompleteLspRequest(ticket);

    DocumentTabViewModel? ILspNavigationQueryHost.ActiveTab => ActiveTab;

    LspLocation? ILspNavigationQueryHost.SymbolDeclaration
    {
        get => SymbolDeclaration;
        set => SymbolDeclaration = value;
    }

    System.Collections.ObjectModel.ObservableCollection<ReferenceItemViewModel> ILspNavigationQueryHost.References =>
        References;

    string ILspNavigationQueryHost.ReferenceSummaryText
    {
        get => ReferenceSummaryText;
        set => ReferenceSummaryText = value;
    }

    bool ILspNavigationQueryHost.ReferencesIndexIncomplete
    {
        get => ReferencesIndexIncomplete;
        set => ReferencesIndexIncomplete = value;
    }

    int ILspNavigationQueryHost.ReferenceTotalCount
    {
        get => ReferenceTotalCount;
        set => ReferenceTotalCount = value;
    }

    string ILspNavigationQueryHost.WorkspaceIndexStatusText => WorkspaceIndexStatusText;

    string ILspNavigationQueryHost.StatusBarMessage
    {
        get => StatusBarMessage;
        set => StatusBarMessage = value;
    }

    bool ILspNavigationQueryHost.IsBottomDebugAreaVisible
    {
        get => IsBottomDebugAreaVisible;
        set => IsBottomDebugAreaVisible = value;
    }

    int ILspNavigationQueryHost.BottomTabIndex
    {
        get => BottomTabIndex;
        set => BottomTabIndex = value;
    }

    Func<IReadOnlyList<NavigationLocation>, Task<NavigationLocation?>>? ILspNavigationQueryHost.ChooseNavigationLocationAsync =>
        ChooseNavigationLocationAsync;

    Task ILspNavigationQueryHost.NavigateToHistoryLocationAsync(NavigationLocation location, bool recordVisit) =>
        NavigateToHistoryLocationAsync(location, recordVisit);

    IReadOnlyList<NavigationLocation> ILspNavigationQueryHost.GetDefinitionLocations(IReadOnlyList<LspLocation> locations) =>
        GetDefinitionLocations(locations);

    Task<bool> ILspNavigationQueryHost.ApplyWorkspaceEditSafelyAsync(LspWorkspaceEdit edit) =>
        ApplyWorkspaceEditSafelyAsync(edit);

    void ILspNavigationQueryHost.NotifySymbolDeclarationChanged() => OnPropertyChanged(nameof(SymbolDeclaration));

    (LspRequestTicket Ticket, CancellationToken Token) ILspNavigationQueryHost.BeginLspRequest(
        string feature, string filePath, int documentVersion) =>
        BeginLspRequest(feature, filePath, documentVersion);

    bool ILspNavigationQueryHost.IsLspRequestCurrent(LspRequestTicket ticket, string filePath, int currentDocumentVersion) =>
        IsLspRequestCurrent(ticket, filePath, currentDocumentVersion);

    void ILspNavigationQueryHost.CompleteLspRequest(LspRequestTicket ticket) => CompleteLspRequest(ticket);
} 
