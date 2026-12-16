using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.ViewModels;

public sealed partial class MainViewModel
{
    private readonly NavigationHistory _navigation = new();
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

    public NavigationHistory Navigation => _navigation;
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

    public ObservableCollection<HierarchyNodeViewModel> HierarchyRoots { get; } = [];

    public IReadOnlyList<string> ProblemSourceFilterOptions { get; } = ["全部", "语言服务", "项目检查", "CLI 运行"];

    public ObservableCollection<string> ProblemProjectFilterOptions { get; } = ["全部"];

    public bool HasNavigationBack => _navigation.BackStack.Count > 0;
    public bool HasNavigationForward => _navigation.ForwardStack.Count > 0;
    public bool HasLastEdit => _navigation.LastEdit is not null;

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
                    inlayHints = t.Result.Value
                        .Where(hint => (hint.Kind == 1 && wantParamHints) ||
                                       (hint.Kind != 1 && wantInferredHints))
                        .ToList();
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
        => locations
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
            })
            .ToList();

    // ==================== E2 导航历史 ====================

    public void RecordNavigationVisit(string filePath, int line, int column, NavigationSelection? selection = null)
    {
        if (_suppressNavigationRecording || string.IsNullOrWhiteSpace(filePath) || line <= 0) return;
        _navigation.RecordVisit(new NavigationLocation(filePath, line, Math.Max(1, column), selection));
        NotifyNavigationChanged();
    }

    public void RecordNavigationEdit(string filePath, int line, int column, NavigationSelection? selection = null)
    {
        if (_suppressNavigationRecording || string.IsNullOrWhiteSpace(filePath) || line <= 0) return;
        _navigation.RecordEdit(new NavigationLocation(filePath, line, Math.Max(1, column), selection));
        NotifyNavigationChanged();
    }

    private void NotifyNavigationChanged()
    {
        NavigationStatusText = _navigation.Current is { } current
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
        if (!_navigation.GoBack(out var target) || target is null)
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
        if (!_navigation.GoForward(out var target) || target is null)
        {
            StatusBarMessage = "没有可前进的导航位置";
            return;
        }

        NotifyNavigationChanged();
        await RestoreHistoryTargetAsync(target);
    }

    [RelayCommand]
    public async Task GoToLastEditAsync()
    {
        if (_navigation.LastEdit is not { } target)
        {
            StatusBarMessage = "当前会话还没有编辑位置";
            return;
        }

        _suppressNavigationRecording = true;
        try
        {
            if (FindOpenTabByPath(target.FilePath) is null && File.Exists(target.FilePath))
            {
                await OpenFileAsync(target.FilePath);
            }

            _navigation.RecordVisit(target);
            NotifyNavigationChanged();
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
    public async Task OpenRecentLocationsAsync()
    {
        if (_navigation.RecentLocations.Count == 0)
        {
            StatusBarMessage = "没有最近导航位置";
            return;
        }

        if (ChooseNavigationLocationAsync is null)
        {
            await RestoreHistoryTargetAsync(_navigation.RecentLocations[0]);
            return;
        }

        var chosen = await ChooseNavigationLocationAsync(_navigation.RecentLocations.ToList());
        if (chosen is null) return;
        _navigation.RecordVisit(chosen);
        NotifyNavigationChanged();
        await RestoreHistoryTargetAsync(chosen);
    }

    public void ClearNavigationHistory()
    {
        _navigation.Clear();
        NotifyNavigationChanged();
    }

    // ==================== G1/G2 项目配置推送与项目检查 ====================

    public long ConfigRevision => _configRevision;

    public IReadOnlyList<string> CollectConfiguredProjectRoots()
    {
        var roots = new List<string>();
        void Add(string? root)
        {
            if (string.IsNullOrWhiteSpace(root)) return;
            string full;
            try { full = Path.GetFullPath(root); }
            catch { return; }
            if (!roots.Contains(full, OperatingSystem.IsMacOS() || OperatingSystem.IsWindows()
                    ? StringComparer.OrdinalIgnoreCase
                    : StringComparer.Ordinal))
            {
                roots.Add(full);
            }
        }

        Add(_activeProjectContext.RootDirectory);
        Add(_workspaceService.Current.RootDirectory);
        foreach (var tab in OpenTabs.Where(t => t.IsOld8File && !string.IsNullOrWhiteSpace(t.FilePath)))
        {
            try
            {
                Add(_workspaceService.ResolveDocumentContext(tab.FilePath).RootDirectory);
            }
            catch
            {
                // 无法解析上下文的标签不阻塞其它根配置同步。
            }
        }

        return roots;
    }

    public object BuildProjectConfigurationPayload(IReadOnlyList<string> roots)
    {
        var editor = CurrentSettings.Editor;
        var items = roots.Select(root => new ProjectConfigurationItem(
            LspClient.ToDocumentUri(root),
            ProjectConfigurationPayloadBuilder.NormalizeMode(SelectedMode.ToString().ToLowerInvariant()),
            editor.ParameterHints,
            editor.InferredTypeHints,
            editor.CodeLensReferences,
            new Dictionary<string, string>(editor.DiagnosticRules, StringComparer.Ordinal),
            editor.DiagnosticsLevel)).ToList();
        return new { projects = items };
    }

    public async Task PushProjectConfigurationAsync()
    {
        if (!_lspClient.IsRunning) return;
        var roots = CollectConfiguredProjectRoots();
        if (roots.Count == 0) return;
        var revision = (int)Interlocked.Increment(ref _configRevision);
        try
        {
            var payload = BuildProjectConfigurationPayload(roots);
            await _lspClient.DidChangeConfigurationAsync(payload, revision);
        }
        catch (Exception ex)
        {
            AppendBuildLog($"[LSP] 同步项目配置失败：{ex.Message}");
        }
    }

    [RelayCommand]
    public async Task InspectCurrentProjectAsync()
    {
        var root = _activeProjectContext.RootDirectory ?? _workspaceService.Current.RootDirectory;
        if (string.IsNullOrWhiteSpace(root))
        {
            ProjectInspectionStatusText = "未打开项目，无法执行项目检查。";
            StatusBarMessage = ProjectInspectionStatusText;
            return;
        }

        if (!_lspClient.IsRunning)
        {
            await EnsureLspStartedAsync(root);
        }

        if (!_lspClient.IsRunning)
        {
            ProjectInspectionStatusText = "语言服务未连接，无法执行项目检查。";
            StatusBarMessage = ProjectInspectionStatusText;
            return;
        }

        await PushProjectConfigurationAsync();

        CancelProjectInspectionQuietly();
        var generation = ++_projectInspectionGeneration;
        var cts = new CancellationTokenSource();
        _projectInspectionCts = cts;
        _projectInspectionRoot = root;
        var runId = $"inspect-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
        _projectInspectionRunId = runId;
        var mode = SelectedMode.ToString().ToLowerInvariant();
        ProjectInspectionStatusText = $"项目检查中：{root}（{mode}）";

        try
        {
            var result = await _lspClient.RequestProjectInspectionAsync(
                new LspProjectInspectionRequest(LspClient.ToDocumentUri(root), runId),
                cts.Token);
            if (generation != _projectInspectionGeneration ||
                cts.IsCancellationRequested ||
                !_lspClient.IsRunning ||
                !string.Equals(_projectInspectionRoot, root, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (result is null)
            {
                ProjectInspectionStatusText = "项目检查未返回结果。";
                return;
            }

            _projectInspectionStore.ReplaceRoot(root, result);
            RefreshProjectFilterOptions();
            RebuildProblemsList();
            ProjectInspectionStatusText = _projectInspectionStore.GetSummary(root)?.Describe(mode)
                ?? $"项目检查完成（{mode}）";
            StatusBarMessage = ProjectInspectionStatusText;
        }
        catch (OperationCanceledException)
        {
            if (generation == _projectInspectionGeneration)
            {
                ProjectInspectionStatusText = "项目检查已取消；已取消的部分不计为已检查。";
                StatusBarMessage = ProjectInspectionStatusText;
            }
        }
        catch (Exception ex)
        {
            if (generation == _projectInspectionGeneration)
            {
                ProjectInspectionStatusText = $"项目检查失败：{ex.Message}";
            }
        }
        finally
        {
            if (ReferenceEquals(_projectInspectionCts, cts))
            {
                _projectInspectionCts = null;
            }

            cts.Dispose();
        }
    }

    public Task InspectProjectAsync() => InspectCurrentProjectAsync();

    [RelayCommand]
    public void CancelProjectInspection()
    {
        if (_projectInspectionCts is null)
        {
            StatusBarMessage = "当前没有正在进行的项目检查。";
            return;
        }

        _projectInspectionRunId = null;
        _projectInspectionCts.Cancel();
        ProjectInspectionStatusText = "正在取消项目检查…";
    }

    private void CancelProjectInspectionQuietly()
    {
        if (_projectInspectionCts is null) return;
        _projectInspectionRunId = null;
        _projectInspectionCts.Cancel();
    }

    private void CancelProjectInspection(string message)
    {
        CancelProjectInspectionQuietly();
        _projectInspectionGeneration++;
        _projectInspectionStore.ClearAll();
        RefreshProjectFilterOptions();
        RebuildProblemsList();
        ProjectInspectionStatusText = message;
    }

    public IReadOnlyList<(string FilePath, string Reason)> GetUninspectedProjectFiles(string? root = null)
    {
        root ??= _projectInspectionRoot ?? _activeProjectContext.RootDirectory ?? _workspaceService.Current.RootDirectory;
        return string.IsNullOrWhiteSpace(root) ? [] : _projectInspectionStore.GetUninspected(root);
    }

    private void RefreshProjectFilterOptions()
    {
        ProblemProjectFilterOptions.Clear();
        ProblemProjectFilterOptions.Add("全部");
        foreach (var issue in _projectInspectionStore.GetAllIssues())
        {
            var name = Path.GetFileName(issue.RootDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.IsNullOrWhiteSpace(name) && !ProblemProjectFilterOptions.Contains(name))
            {
                ProblemProjectFilterOptions.Add(name);
            }
        }

        if (!ProblemProjectFilterOptions.Contains(ProblemProjectFilter))
        {
            ProblemProjectFilter = "全部";
        }
    }

    partial void OnProblemSourceFilterChanged(string value) => RebuildProblemsList();
    partial void OnProblemProjectFilterChanged(string value) => RebuildProblemsList();

    internal void OnProjectRootOrModeInvalidated()
    {
        CancelProjectInspectionQuietly();
        _projectInspectionGeneration++;
        _projectInspectionStore.ClearAll();
        RefreshProjectFilterOptions();
        RebuildProblemsList();
        ProjectInspectionStatusText = "项目检查结果已失效，请重新检查。";
    }

    internal async Task RefreshProjectInspectionAfterBufferClosedAsync(DocumentTabViewModel tab)
    {
        if (!tab.IsOld8File || !_lspClient.IsRunning) return;
        var root = _activeProjectContext.RootDirectory ?? _workspaceService.Current.RootDirectory;
        if (string.IsNullOrWhiteSpace(root) || _projectInspectionStore.GetSummary(root) is null) return;
        await InspectCurrentProjectAsync();
    }

    // ==================== H1 行内测试入口 ====================

    public IReadOnlyList<TestCaseRowViewModel> GetTestsForFileLine(string? filePath, int line)
    {
        if (string.IsNullOrWhiteSpace(filePath) || line <= 0) return [];
        return TestCases
            .Where(row => row.Line == line &&
                          string.Equals(Path.GetFullPath(row.FilePath), Path.GetFullPath(filePath), StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public async Task RunTestCaseAsync(TestCaseRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        SelectedTestCase = row;
        await RunSelectedTestAsync();
    }

    public async Task DebugTestCaseAsync(TestCaseRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        SelectedTestCase = row;
        await DebugSelectedTestAsync();
    }

    public async Task JumpToTestCaseAsync(TestCaseRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Line <= 0) return;
        await JumpToSourceAsync(row.FilePath, row.Line, row.Column + 1);
    }

    // ==================== E2 调用层次与类型层次 ====================

    public Task ShowCallHierarchyAsync() => ShowHierarchyAsync(HierarchyKind.Call);

    public Task ShowTypeHierarchyAsync() => ShowHierarchyAsync(HierarchyKind.Type);

    private async Task ShowHierarchyAsync(HierarchyKind kind)
    {
        BottomTabIndex = 7;
        var isCall = kind == HierarchyKind.Call;
        var featureLabel = isCall ? "调用层次" : "类型层次";
        HierarchyTitle = featureLabel;
        var prepareOverride = isCall ? CallHierarchyPrepareOverride : TypeHierarchyPrepareOverride;

        if (ActiveTab is not DocumentTabViewModel tab)
        {
            ResetHierarchy("请先打开 .old8 文档并将光标放在符号上。");
            return;
        }

        if (!tab.IsOld8File)
        {
            ResetHierarchy("仅支持 .old8 源码文档。");
            return;
        }

        if (prepareOverride is null)
        {
            if (!_lspClient.IsRunning)
            {
                ResetHierarchy($"语言服务器尚未连接，无法获取{featureLabel}。");
                return;
            }

            var supported = isCall ? _lspCapabilities.CallHierarchy : _lspCapabilities.TypeHierarchy;
            if (!supported)
            {
                ResetHierarchy($"当前语言服务不支持{featureLabel}。");
                return;
            }
        }

        CancelHierarchyRequests();
        _hierarchyCts = new CancellationTokenSource();
        var generation = _hierarchyGeneration;
        var requestToken = _hierarchyCts.Token;
        var line = Math.Max(0, tab.CaretLine - 1);
        var column = Math.Max(0, tab.CaretColumn - 1);
        var (ticket, coordinatorToken) = BeginLspRequest(
            isCall ? "callHierarchy" : "typeHierarchy",
            tab.FilePath,
            tab.DocumentVersion);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(requestToken, coordinatorToken);
        HierarchyRoots.Clear();
        HierarchyStatusText = $"正在获取{featureLabel}…";
        try
        {
            IReadOnlyList<LspHierarchyItem> items;
            if (isCall)
            {
                var requester = prepareOverride ?? _lspClient.RequestCallHierarchyAsync;
                items = await requester(tab.FilePath, line, column, linked.Token);
            }
            else
            {
                var requester = prepareOverride ?? _lspClient.RequestTypeHierarchyAsync;
                items = await requester(tab.FilePath, line, column, linked.Token);
            }

            if (generation != _hierarchyGeneration || linked.IsCancellationRequested ||
                !IsLspRequestCurrent(ticket, tab.FilePath, tab.DocumentVersion))
            {
                return;
            }

            if (items.Count == 0)
            {
                HierarchyStatusText = isCall
                    ? "当前位置没有可用的调用层次（请将光标放在函数或方法名上）。"
                    : "当前位置没有可用的类型层次（请将光标放在类或接口名上）。";
                StatusBarMessage = HierarchyStatusText;
                return;
            }

            foreach (var item in items)
            {
                HierarchyRoots.Add(HierarchyNodeViewModel.Create(HierarchyTreeBuilder.CreateRoot(item, kind)));
            }

            var directionHint = isCall ? "调用者 / 被调用者" : "父类型 / 子类型";
            HierarchyStatusText = $"已定位 {items.Count} 个符号；展开节点加载{directionHint}，双击或 Enter 跳转到位置。";
        }
        catch (OperationCanceledException)
        {
            if (generation == _hierarchyGeneration)
            {
                HierarchyStatusText = $"已取消获取{featureLabel}。";
            }
        }
        catch (Exception ex)
        {
            if (generation == _hierarchyGeneration)
            {
                HierarchyStatusText = $"获取{featureLabel}失败：{ex.Message}";
                StatusBarMessage = HierarchyStatusText;
            }
        }
        finally
        {
            CompleteLspRequest(ticket);
        }
    }

    public async Task ExpandHierarchyNodeAsync(HierarchyNodeViewModel node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!node.CanExpand || node.IsLoading || node.IsLoaded) return;
        if (node.Model is not { } model) return;
        var rootCts = _hierarchyCts;
        if (rootCts is null || rootCts.IsCancellationRequested) return;

        var generation = _hierarchyGeneration;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(rootCts.Token);
        var ct = linked.Token;
        node.BeginLoading();
        try
        {
            var children = new List<HierarchyNode>();
            if (model.Kind == HierarchyKind.Call)
            {
                if (model.Role is HierarchyNodeRole.Root or HierarchyNodeRole.Caller)
                {
                    var incoming = await RequestIncomingHierarchyAsync(model.Item, ct);
                    children.AddRange(HierarchyTreeBuilder.BuildCallChildren(model, incoming, incoming: true));
                }

                if (model.Role is HierarchyNodeRole.Root or HierarchyNodeRole.Callee)
                {
                    var outgoing = await RequestOutgoingHierarchyAsync(model.Item, ct);
                    children.AddRange(HierarchyTreeBuilder.BuildCallChildren(model, outgoing, incoming: false));
                }
            }
            else
            {
                if (model.Role is HierarchyNodeRole.Root or HierarchyNodeRole.Supertype)
                {
                    var supertypes = await RequestSupertypesHierarchyAsync(model.Item, ct);
                    children.AddRange(HierarchyTreeBuilder.BuildTypeChildren(model, supertypes, supertypes: true));
                }

                if (model.Role is HierarchyNodeRole.Root or HierarchyNodeRole.Subtype)
                {
                    var subtypes = await RequestSubtypesHierarchyAsync(model.Item, ct);
                    children.AddRange(HierarchyTreeBuilder.BuildTypeChildren(model, subtypes, supertypes: false));
                }
            }

            if (generation != _hierarchyGeneration || ct.IsCancellationRequested) return;
            node.CompleteLoading(children.Select(HierarchyNodeViewModel.Create).ToList(), null);
        }
        catch (OperationCanceledException)
        {
            if (generation == _hierarchyGeneration)
            {
                node.CompleteLoading([], "已取消");
            }
        }
        catch (Exception ex)
        {
            if (generation == _hierarchyGeneration)
            {
                node.CompleteLoading([], ex.Message);
            }
        }
    }

    public async Task JumpToHierarchyNodeAsync(HierarchyNodeViewModel node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.IsPlaceholder || node.Line <= 0 || string.IsNullOrWhiteSpace(node.FilePath)) return;
        await JumpToSourceAsync(node.FilePath, node.Line, Math.Max(1, node.Column));
    }

    private Task<IReadOnlyList<LspCallHierarchyEdge>> RequestIncomingHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct) =>
        IncomingHierarchyOverride is { } request
            ? request(item, ct)
            : _lspClient.RequestIncomingCallEdgesAsync(item, ct);

    private Task<IReadOnlyList<LspCallHierarchyEdge>> RequestOutgoingHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct) =>
        OutgoingHierarchyOverride is { } request
            ? request(item, ct)
            : _lspClient.RequestOutgoingCallEdgesAsync(item, ct);

    private Task<IReadOnlyList<LspHierarchyItem>> RequestSupertypesHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct) =>
        SupertypesOverride is { } request
            ? request(item, ct)
            : _lspClient.RequestSupertypesAsync(item, ct);

    private Task<IReadOnlyList<LspHierarchyItem>> RequestSubtypesHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct) =>
        SubtypesOverride is { } request
            ? request(item, ct)
            : _lspClient.RequestSubtypesAsync(item, ct);

    private void CancelHierarchyRequests()
    {
        _hierarchyGeneration++;
        if (_hierarchyCts is null) return;
        _hierarchyCts.Cancel();
        _hierarchyCts.Dispose();
        _hierarchyCts = null;
    }

    private void ResetHierarchy(string status)
    {
        CancelHierarchyRequests();
        HierarchyRoots.Clear();
        HierarchyStatusText = status;
    }

    public async Task<LspChangeSignatureImpactResult?> RequestChangeSignatureImpactAsync(
        int line,
        int character,
        string? parameterName = null,
        string? newName = null,
        CancellationToken cancellationToken = default,
        string? filePath = null)
    {
        var tab = string.IsNullOrWhiteSpace(filePath)
            ? ActiveTab
            : FindOpenTabByPath(filePath!) ?? ActiveTab;
        if (tab is not { IsOld8File: true } || !IsLspRequestAvailable)
        {
            return null;
        }

        try
        {
            var requester = ChangeSignatureImpactOverride;
            if (requester is not null)
            {
                return await requester(tab.FilePath, line, character, parameterName, newName, cancellationToken);
            }

            return await _lspClient.RequestChangeSignatureImpactAsync(
                tab.FilePath,
                line,
                character,
                parameterName,
                newName,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            StatusBarMessage = $"获取签名影响失败：{ex.Message}";
            return null;
        }
    }

    public async Task<bool> ApplyChangeSignatureImpactAsync(LspChangeSignatureImpactResult? result)
    {
        var edit = SignatureImpactPresenter.BuildWorkspaceEdit(result);
        if (edit is null)
        {
            var reason = result is null
                ? "缺少签名影响预览，无法应用。"
                : SignatureImpactPresenter.Present(result).ApplyDisabledReason ?? "当前签名变更无法应用。";
            StatusBarMessage = reason;
            return false;
        }

        var ok = await ApplyWorkspaceEditSafelyAsync(edit);
        if (ok)
        {
            StatusBarMessage = $"已应用参数改名（影响 {edit.AffectedFileCount} 个文件）";
        }

        return ok;
    }

}
