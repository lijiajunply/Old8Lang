using System.Collections.ObjectModel;
using Old8Lang.Ide.Models;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.ViewModels;
public sealed partial class MainViewModel
{
    private readonly LspRequestCoordinator _lspRequests = new();
    private readonly Dictionary<string, DocumentDecorationSnapshot> _decorationsByFile = new(StringComparer.OrdinalIgnoreCase);
    private readonly ProjectInspectionStore _projectInspectionStore = new();
    private CancellationTokenSource? _projectInspectionCts;
    private string? _projectInspectionRoot;
    private string? _projectInspectionRunId;
    private int _projectInspectionGeneration;
    private long _configRevision;
    private bool _suppressNavigationRecording;
    private bool _projectInspectionEventsAttached;
    private LspCapabilitySnapshot _lspCapabilities = LspCapabilitySnapshot.None;
    private CancellationTokenSource? _hierarchyCts;
    private int _hierarchyGeneration;

    public NavigationHistory Navigation => LspNavigation.Navigation;
    public LspCapabilitySnapshot LspCapabilities => _lspCapabilities;
    public ProjectInspectionStore ProjectInspectionStore => _projectInspectionStore;

    [ObservableProperty]
    private string _projectInspectionStatusText = "未检查";

    [ObservableProperty]
    private string _problemSourceFilter = "全部";

    [ObservableProperty]
    private string _problemProjectFilter = "全部";

    [ObservableProperty]
    private string _navigationStatusText = "";

    [ObservableProperty]
    private string _hierarchyTitle = "调用/类型层次";

    [ObservableProperty]
    private string _hierarchyStatusText = "在符号上运行“调用层次”或“类型层次”。";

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

    private string LspCapsParamHint() => _lspCapabilities.InlayHints ? "支持" : "不可用";
    private string LspCapsHighlight() => _lspCapabilities.DocumentHighlights ? "支持" : "不可用";
    private string LspCapsFolding() => _lspCapabilities.FoldingRanges ? "支持" : "不可用";
    private string LspCapsLinks() => _lspCapabilities.DocumentLinks ? "支持" : "不可用";
    private string LspCapsSemantic() => _lspCapabilities.SemanticTokens ? "支持" : "不可用";
    private string LspCapsSelection() => _lspCapabilities.SelectionRanges ? "支持" : "不可用";
    private string LspCapsCall() => _lspCapabilities.CallHierarchy ? "支持" : "不可用";
    private string LspCapsType() => _lspCapabilities.TypeHierarchy ? "支持" : "不可用";

    internal void OnLspStarted()
    {
        _lspRequests.OnServiceRestarted();
        _lspCapabilities = LspCapabilitySnapshot.FromClient(_lspClient);
        ClearAllDocumentDecorations();
        OnPropertyChanged(nameof(LspCapabilities));
        OnPropertyChanged(nameof(DescribeLspCapabilities));
        ResetHierarchy("语言服务已重启，请重新获取调用/类型层次。");
        AttachProjectInspectionEvents();
    }

    internal void OnLspStopped()
    {
        _lspRequests.OnServiceRestarted();
        _lspCapabilities = LspCapabilitySnapshot.None;
        ClearAllDocumentDecorations();
        _workspaceIndexIncomplete = false;
        ResetHierarchy("语言服务已停止，无法获取调用/类型层次。");
        CancelProjectInspection("语言服务已重启，当前项目检查已失效。");
    }

    private void AttachProjectInspectionEvents()
    {
        if (_projectInspectionEventsAttached) return;
        _projectInspectionEventsAttached = true;
        _lspClient.ProjectInspectionProgressReceived += progress =>
        {
            if (progress.RunId is not null && !string.Equals(progress.RunId, _projectInspectionRunId, StringComparison.Ordinal))
            {
                return;
            }

            var update = () =>
            {
                if (_projectInspectionRoot is null) return;
                ProjectInspectionStatusText = progress.IsComplete
                    ? $"项目检查完成：{progress.Analyzed}/{progress.Total} 个文件"
                    : $"项目检查中：{progress.Processed}/{progress.Total}（已分析 {progress.Analyzed}，问题 {progress.Issues}）";
            };
            if (Dispatcher.UIThread.CheckAccess()) update();
            else Dispatcher.UIThread.Post(update);
        };
    }

    // ==================== D1/D2 文档装饰与请求生命周期 ====================

    public (LspRequestTicket Ticket, CancellationToken Token) BeginLspRequest(
        string feature,
        string filePath,
        int documentVersion)
    {
        AttachProjectInspectionEvents();
        return _lspRequests.Begin(feature, LspClient.ToDocumentUri(filePath), documentVersion);
    }

    public bool IsLspRequestCurrent(LspRequestTicket ticket, string filePath, int currentDocumentVersion)
    {
        if (!_lspRequests.IsValidForVersion(ticket, currentDocumentVersion)) return false;
        if (!string.Equals(ticket.DocumentUri, LspClient.ToDocumentUri(filePath), StringComparison.Ordinal)) return false;
        var tab = FindOpenTabByPath(filePath);
        return tab is not null && tab.DocumentVersion == currentDocumentVersion;
    }

    public void CompleteLspRequest(LspRequestTicket ticket) => _lspRequests.Complete(ticket);

    public DocumentDecorationSnapshot? GetDecorationsForFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        return _decorationsByFile.TryGetValue(filePath, out var snapshot) ? snapshot : null;
    }

    public void InvalidateDocumentDecorations(string filePath)
    {
        _lspRequests.InvalidateDocument(LspClient.ToDocumentUri(filePath));
        if (_decorationsByFile.Remove(filePath))
        {
            EditorDecorationsChanged?.Invoke();
        }
    }

    private void ClearAllDocumentDecorations()
    {
        _decorationsByFile.Clear();
        EditorDecorationsChanged?.Invoke();
    }

    /// <summary>
    /// 按能力与用户开关请求当前文档的可见区装饰；每个功能通过票据校验版本/服务代次，
    /// 过期、取消或重启后的响应一律不写入当前缓冲。
    /// </summary>
    public async Task RefreshDocumentDecorationsAsync(
        DocumentTabViewModel? tab = null,
        VisibleRange? visibleRange = null,
        CancellationToken cancellationToken = default)
    {
        tab ??= ActiveTab;
        if (tab is not { IsOld8File: true, IsReadOnly: false })
        {
            return;
        }

        var path = tab.FilePath;
        var version = tab.DocumentVersion;
        var editor = CurrentSettings.Editor;
        var caps = _lspCapabilities;

        if (!_lspClient.IsRunning || caps == LspCapabilitySnapshot.None)
        {
            if (_decorationsByFile.Remove(path)) EditorDecorationsChanged?.Invoke();
            return;
        }

        var lines = Math.Max(1, tab.Document.LineCount);
        var view = visibleRange is { IsValid: true }
            ? visibleRange
            : new VisibleRange(0, Math.Min(lines - 1, Math.Max(0, tab.CaretLine + 80)));
        var startLine = Math.Clamp(view.StartLine, 0, lines - 1);
        var endLine = Math.Clamp(view.EndLine, startLine, lines - 1);
        var caretLine = Math.Clamp(tab.CaretLine - 1, 0, lines - 1);
        var caretChar = Math.Max(0, tab.CaretColumn - 1);
        var wantParamHints = editor.ParameterHints;
        var wantInferredHints = editor.InferredTypeHints;
        var wantInlay = caps.InlayHints && (wantParamHints || wantInferredHints);

        async Task<(bool Ok, T? Value)> RunAsync<T>(
            string feature,
            Func<LspRequestTicket, CancellationToken, Task<T>> request) where T : class
        {
            if (!_lspClient.IsRunning) return (false, null);
            var (ticket, token) = BeginLspRequest(feature, path, version);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cancellationToken);
            try
            {
                var value = await request(ticket, linked.Token);
                if (!IsLspRequestCurrent(ticket, path, version))
                {
                    return (false, null);
                }

                return (true, value);
            }
            catch (OperationCanceledException)
            {
                return (false, null);
            }
            catch
            {
                return (false, null);
            }
            finally
            {
                CompleteLspRequest(ticket);
            }
        }

        IReadOnlyList<LspInlayHint> inlayHints = [];
        IReadOnlyList<LspDocumentHighlight> highlights = [];
        IReadOnlyList<LspRange> selectionRanges = [];
        IReadOnlyList<LspFoldingRange> foldingRanges = [];
        IReadOnlyList<LspDocumentLink> links = [];
        IReadOnlyList<LspSemanticToken> semanticTokens = [];

        var tasks = new List<Task>();

        if (wantInlay)
        {
            var endLineLength = tab.Document.GetLineByNumber(endLine + 1).Length;
            var range = new LspRange(
                new LspPosition(startLine, 0),
                new LspPosition(endLine, Math.Max(0, endLineLength)));
            tasks.Add(RunAsync("inlayHint", (_, ct) => _lspClient.RequestInlayHintsAsync(path, range, ct))
                .ContinueWith(t =>
                {
                    if (!t.Result.Ok || t.Result.Value is null) return;
                    inlayHints = [.. t.Result.Value
                        .Where(hint => (hint.Kind == 1 && wantParamHints) ||
                                       (hint.Kind != 1 && wantInferredHints))];
                }, TaskScheduler.Default));
        }

        if (editor.DocumentHighlights && caps.DocumentHighlights)
        {
            tasks.Add(RunAsync("documentHighlight", (_, ct) =>
                    _lspClient.RequestDocumentHighlightsAsync(path, caretLine, caretChar, ct))
                .ContinueWith(t =>
                {
                    if (t.Result.Ok && t.Result.Value is not null) highlights = t.Result.Value;
                }, TaskScheduler.Default));
        }

        if (caps.SelectionRanges)
        {
            tasks.Add(RunAsync("selectionRange", (_, ct) =>
                    _lspClient.RequestSelectionRangesAsync(path, caretLine, caretChar, ct))
                .ContinueWith(t =>
                {
                    if (t.Result.Ok && t.Result.Value is not null) selectionRanges = t.Result.Value;
                }, TaskScheduler.Default));
        }

        if (editor.Folding && caps.FoldingRanges)
        {
            tasks.Add(RunAsync("foldingRange", (_, ct) => _lspClient.RequestFoldingRangesAsync(path, ct))
                .ContinueWith(t =>
                {
                    if (t.Result.Ok && t.Result.Value is not null) foldingRanges = t.Result.Value;
                }, TaskScheduler.Default));
        }

        if (editor.DocumentLinks && caps.DocumentLinks)
        {
            tasks.Add(RunAsync("documentLink", (_, ct) => _lspClient.RequestDocumentLinksAsync(path, ct))
                .ContinueWith(t =>
                {
                    if (t.Result.Ok && t.Result.Value is not null) links = t.Result.Value;
                }, TaskScheduler.Default));
        }

        if (editor.SemanticTokens && caps.SemanticTokens)
        {
            tasks.Add(RunAsync("semanticTokens", (_, ct) => _lspClient.RequestSemanticTokensAsync(path, ct))
                .ContinueWith(t =>
                {
                    if (t.Result.Ok && t.Result.Value is not null) semanticTokens = t.Result.Value;
                }, TaskScheduler.Default));
        }

        await Task.WhenAll(tasks).ConfigureAwait(true);

        // 任一请求期间文档被编辑/关闭/服务重启，则整组结果丢弃。
        if (!_lspClient.IsRunning ||
            !ReferenceEquals(FindOpenTabByPath(path), tab) ||
            tab.DocumentVersion != version ||
            cancellationToken.IsCancellationRequested)
        {
            return;
        }

        _decorationsByFile[path] = new DocumentDecorationSnapshot(
            path,
            version,
            inlayHints,
            highlights,
            selectionRanges,
            foldingRanges,
            links,
            semanticTokens,
            new VisibleRange(startLine, endLine));
        EditorDecorationsChanged?.Invoke();
    }

    public LspRange? GetParentSelectionRange(int fromLine, int fromCharacter, int toLine, int toCharacter, string direction)
    {
        var snapshot = GetDecorationsForFile(ActiveTab?.FilePath);
        if (snapshot is null || snapshot.SelectionRanges.Count == 0) return null;
        static int StartKey(LspRange r) => r.Start.Line * 100000 + r.Start.Character;
        static int EndKey(LspRange r) => r.End.Line * 100000 + r.End.Character;
        var currentStart = fromLine * 100000 + fromCharacter;
        var currentEnd = toLine * 100000 + toCharacter;

        if (direction == "expand")
        {
            foreach (var range in snapshot.SelectionRanges)
            {
                var s = StartKey(range);
                var e = EndKey(range);
                if (s <= currentStart && e >= currentEnd && (s < currentStart || e > currentEnd))
                {
                    return range;
                }
            }

            return snapshot.SelectionRanges.LastOrDefault();
        }

        for (var i = snapshot.SelectionRanges.Count - 1; i >= 0; i--)
        {
            var range = snapshot.SelectionRanges[i];
            var s = StartKey(range);
            var e = EndKey(range);
            if (s >= currentStart && e <= currentEnd && (s > currentStart || e < currentEnd))
            {
                return range;
            }
        }

        return snapshot.SelectionRanges.FirstOrDefault();
    }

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

    // ==================== E2 导航历史 ====================

    public void RecordNavigationVisit(string filePath, int line, int column, NavigationSelection? selection = null)
    {
        if (_suppressNavigationRecording || string.IsNullOrWhiteSpace(filePath) || line <= 0) return;
        LspNavigation.Navigation.RecordVisit(new NavigationLocation(filePath, line, Math.Max(1, column), selection));
        NotifyNavigationChanged();
    }

    public void RecordNavigationEdit(string filePath, int line, int column, NavigationSelection? selection = null)
    {
        if (_suppressNavigationRecording || string.IsNullOrWhiteSpace(filePath) || line <= 0) return;
        LspNavigation.Navigation.RecordEdit(new NavigationLocation(filePath, line, Math.Max(1, column), selection));
        NotifyNavigationChanged();
    }

    private void NotifyNavigationChanged()
    {
        NavigationStatusText = LspNavigation.Navigation.Current is { } current
            ? $"位置：{Path.GetFileName(current.FilePath)}:{current.Line}:{current.Column}"
            : "";
        OnPropertyChanged(nameof(HasNavigationBack));
        OnPropertyChanged(nameof(HasNavigationForward));
        OnPropertyChanged(nameof(HasLastEdit));
    }

    public async Task NavigateToHistoryLocationAsync(
        NavigationLocation location,
        bool recordVisit = true)
    {
        if (!string.IsNullOrWhiteSpace(location.FilePath) && File.Exists(location.FilePath))
        {
            await OpenFileAsync(location.FilePath);
            var tab = FindOpenTabByPath(location.FilePath);
            if (tab is null) return;
            if (tab.IsFormMode) tab.IsFormMode = false;
        }

        var restore = true;
        if (recordVisit)
        {
            _suppressNavigationRecording = true;
            try
            {
                RecordNavigationVisit(location.FilePath, location.Line, location.Column, location.Selection);
            }
            finally
            {
                _suppressNavigationRecording = false;
            }
        }

        if (restore)
        {
            NavigateToLocationRequested?.Invoke(location.FilePath, location.Line, location.Column);
            if (location.Selection is not null)
            {
                NavigationRestoreRequested?.Invoke(location);
            }
        }
    }

    private async Task RestoreHistoryTargetAsync(NavigationLocation target)
    {
        _suppressNavigationRecording = true;
        try
        {
            if (!string.IsNullOrWhiteSpace(target.FilePath) && File.Exists(target.FilePath) && FindOpenTabByPath(target.FilePath) is null)
            {
                await OpenFileAsync(target.FilePath);
            }

            NavigateToLocationRequested?.Invoke(target.FilePath, target.Line, target.Column);
            if (target.Selection is not null)
            {
                NavigationRestoreRequested?.Invoke(target);
            }
        }
        finally
        {
            _suppressNavigationRecording = false;
        }
    }

    [RelayCommand]
    public async Task NavigateBackAsync()
    {
        if (!LspNavigation.Navigation.GoBack(out var target) || target is null)
        {
            StatusBarMessage = "没有可后退的导航位置";
            return;
        }

        NotifyNavigationChanged();
        await RestoreHistoryTargetAsync(target);
    }

    [RelayCommand]
    public async Task NavigateForwardAsync()
    {
        if (!LspNavigation.Navigation.GoForward(out var target) || target is null)
        {
            StatusBarMessage = "没有可前进的导航位置";
            return;
        }

        NotifyNavigationChanged();
        await RestoreHistoryTargetAsync(target);
    }
}

