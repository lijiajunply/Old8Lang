using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Services;

namespace Old8Lang.Ide.ViewModels;
public sealed partial class MainViewModel
{
    private readonly LspDocumentDecorationsService _lspDocumentDecorationsService;
    private readonly LspHierarchySessionService _lspHierarchySessionService;

    public NavigationHistory Navigation => LspNavigation.Navigation;
    public LspCapabilitySnapshot LspCapabilities => _lspDocumentDecorationsService.Capabilities;
    public ProjectInspectionStore ProjectInspectionStore => _projectInspectionService.Store;

    [ObservableProperty]
    public partial string ProjectInspectionStatusText { get; set; } = "未检查";

    [ObservableProperty]
    public partial string ProblemSourceFilter { get; set; } = "全部";

    [ObservableProperty]
    public partial string ProblemProjectFilter { get; set; } = "全部";

    [ObservableProperty]
    public partial string NavigationStatusText { get; set; } = "";

    [ObservableProperty]
    public partial string HierarchyTitle { get; set; } = "调用/类型层次";

    [ObservableProperty]
    public partial string HierarchyStatusText { get; set; } = "在符号上运行“调用层次”或“类型层次”。";

    public ObservableCollection<HierarchyNodeViewModel> HierarchyRoots => LspNavigation.HierarchyRoots;

    public IReadOnlyList<string> ProblemSourceFilterOptions { get; } = ["全部", "语言服务", "项目检查", "CLI 运行"];

    public ObservableCollection<string> ProblemProjectFilterOptions => LspNavigation.ProblemProjectFilterOptions;

    public bool HasNavigationBack => LspNavigation.Navigation.BackStack.Count > 0;
    public bool HasNavigationForward => LspNavigation.Navigation.ForwardStack.Count > 0;
    public bool HasLastEdit => LspNavigation.Navigation.LastEdit is not null;

    public event Action<NavigationLocation>? NavigationRestoreRequested;
    public Func<IReadOnlyList<NavigationLocation>, Task<NavigationLocation?>>? ChooseNavigationLocationAsync;

    public string DescribeLspCapabilities() =>
        $"LSP 能力：参数提示={(LspCapsParamHint())}，高亮={(LspCapsHighlight())}，折叠={(LspCapsFolding())}，" +
        $"链接={(LspCapsLinks())}，语义令牌={(LspCapsSemantic())}，选择范围={(LspCapsSelection())}，" +
        $"调用层次={(LspCapsCall())}，类型层次={(LspCapsType())}";

    private string LspCapsParamHint() => LspCapabilities.InlayHints ? "支持" : "不可用";
    private string LspCapsHighlight() => LspCapabilities.DocumentHighlights ? "支持" : "不可用";
    private string LspCapsFolding() => LspCapabilities.FoldingRanges ? "支持" : "不可用";
    private string LspCapsLinks() => LspCapabilities.DocumentLinks ? "支持" : "不可用";
    private string LspCapsSemantic() => LspCapabilities.SemanticTokens ? "支持" : "不可用";
    private string LspCapsSelection() => LspCapabilities.SelectionRanges ? "支持" : "不可用";
    private string LspCapsCall() => LspCapabilities.CallHierarchy ? "支持" : "不可用";
    private string LspCapsType() => LspCapabilities.TypeHierarchy ? "支持" : "不可用";

    internal void OnLspStarted()
    {
        _lspDocumentDecorationsService.OnLspStarted();
        OnPropertyChanged(nameof(LspCapabilities));
        OnPropertyChanged(nameof(DescribeLspCapabilities));
        _lspHierarchySessionService.ResetHierarchy("语言服务已重启，请重新获取调用/类型层次。");
        _projectInspectionService.EnsureEventsAttached();
    }

    internal void OnLspStopped()
    {
        _lspDocumentDecorationsService.OnLspStopped();
        _workspaceIndexIncomplete = false;
        _lspHierarchySessionService.ResetHierarchy("语言服务已停止，无法获取调用/类型层次。");
        _projectInspectionService.CancelProjectInspection("语言服务已重启，当前项目检查已失效。");
    }

    // ==================== D1/D2 文档装饰与请求生命周期 ====================

    public (LspRequestTicket Ticket, CancellationToken Token) BeginLspRequest(
        string feature, string filePath, int documentVersion) =>
        _lspDocumentDecorationsService.BeginLspRequest(feature, filePath, documentVersion);

    public bool IsLspRequestCurrent(LspRequestTicket ticket, string filePath, int currentDocumentVersion) =>
        _lspDocumentDecorationsService.IsLspRequestCurrent(ticket, filePath, currentDocumentVersion);

    public void CompleteLspRequest(LspRequestTicket ticket) =>
        _lspDocumentDecorationsService.CompleteLspRequest(ticket);

    public DocumentDecorationSnapshot? GetDecorationsForFile(string? filePath) =>
        _lspDocumentDecorationsService.GetDecorationsForFile(filePath);

    public void InvalidateDocumentDecorations(string filePath) =>
        _lspDocumentDecorationsService.InvalidateDocumentDecorations(filePath);

    public Task RefreshDocumentDecorationsAsync(
        DocumentTabViewModel? tab = null,
        VisibleRange? visibleRange = null,
        CancellationToken cancellationToken = default) =>
        _lspDocumentDecorationsService.RefreshDocumentDecorationsAsync(tab, visibleRange, cancellationToken);

    public LspRange? GetParentSelectionRange(int fromLine, int fromCharacter, int toLine, int toCharacter, string direction) =>
        _lspDocumentDecorationsService.GetParentSelectionRange(fromLine, fromCharacter, toLine, toCharacter, direction);

    void ILspDocumentDecorationsHost.NotifyEditorDecorationsChanged() => EditorDecorationsChanged?.Invoke();

    void ILspDocumentDecorationsHost.NotifyLspCapabilitiesChanged() =>
        OnPropertyChanged(nameof(LspCapabilities));

    public IReadOnlyList<NavigationLocation> GetDefinitionLocations(IReadOnlyList<LspLocation> locations)
        => [.. locations
            .Select(location =>
            {
                var path = LspClient.FromDocumentUri(location.Uri);
                return new NavigationLocation(
                    path,
                    location.Range.Start.Line + 1,
                    location.Range.Start.Character + 1,
                    new NavigationSelection(
                        location.Range.Start.Line + 1,
                        location.Range.Start.Character + 1,
                        location.Range.End.Line + 1,
                        location.Range.End.Character + 1));
            })];
    DocumentTabViewModel? ILspDocumentDecorationsHost.ActiveTab => ActiveTab;

    IdeSettings ILspDocumentDecorationsHost.CurrentSettings => CurrentSettings;

    DocumentTabViewModel? ILspDocumentDecorationsHost.FindOpenTabByPath(string path) => FindOpenTabByPath(path);
}
