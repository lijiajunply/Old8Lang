using System.Collections.ObjectModel;
using Old8Lang.Ide.Models;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.ViewModels;

/// <summary>Partial implementation split from MainViewModel.RiderExperience.</summary>
public sealed partial class MainViewModel
{

    [RelayCommand]
    public async Task GoToLastEditAsync()
    {
        if (LspNavigation.Navigation.LastEdit is not { } target)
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

            LspNavigation.Navigation.RecordVisit(target);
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
        if (LspNavigation.Navigation.RecentLocations.Count == 0)
        {
            StatusBarMessage = "没有最近导航位置";
            return;
        }

        if (ChooseNavigationLocationAsync is null)
        {
            await RestoreHistoryTargetAsync(LspNavigation.Navigation.RecentLocations[0]);
            return;
        }

        var chosen = await ChooseNavigationLocationAsync([.. LspNavigation.Navigation.RecentLocations]);
        if (chosen is null) return;
        LspNavigation.Navigation.RecordVisit(chosen);
        NotifyNavigationChanged();
        await RestoreHistoryTargetAsync(chosen);
    }

    public void ClearNavigationHistory()
    {
        LspNavigation.Navigation.Clear();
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
        return [.. TestCases
            .Where(row => row.Line == line &&
                          string.Equals(Path.GetFullPath(row.FilePath), Path.GetFullPath(filePath), StringComparison.OrdinalIgnoreCase))];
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

        if (!_lspFeatureGateway.IsRequestAvailable)
        {
            ResetHierarchy($"语言服务器尚未连接，无法获取{featureLabel}。");
            return;
        }

        if (!_lspFeatureGateway.SupportsHierarchy(isCall))
        {
            ResetHierarchy($"当前语言服务不支持{featureLabel}。");
            return;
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
            IReadOnlyList<LspHierarchyItem> items = isCall
                ? await _lspFeatureGateway.PrepareCallHierarchyAsync(tab.FilePath, line, column, linked.Token)
                : await _lspFeatureGateway.PrepareTypeHierarchyAsync(tab.FilePath, line, column, linked.Token);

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
            node.CompleteLoading([.. children.Select(HierarchyNodeViewModel.Create)], null);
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
        _lspFeatureGateway.RequestIncomingHierarchyAsync(item, ct);

    private Task<IReadOnlyList<LspCallHierarchyEdge>> RequestOutgoingHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct) =>
        _lspFeatureGateway.RequestOutgoingHierarchyAsync(item, ct);

    private Task<IReadOnlyList<LspHierarchyItem>> RequestSupertypesHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct) =>
        _lspFeatureGateway.RequestSupertypesHierarchyAsync(item, ct);
}
