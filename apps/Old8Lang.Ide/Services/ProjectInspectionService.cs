using System.Collections.ObjectModel;
using Avalonia.Threading;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Services;

/// <summary>项目配置推送与项目检查编排所需的宿主状态和回调。</summary>
public interface IProjectInspectionHost
{
    WorkspaceState ActiveProjectContext { get; }
    IReadOnlyList<DocumentTabViewModel> OpenTabs { get; }
    IdeSettings CurrentSettings { get; }
    ExecutionMode SelectedMode { get; }
    ObservableCollection<string> ProblemProjectFilterOptions { get; }
    string ProblemProjectFilter { get; set; }
    string ProjectInspectionStatusText { get; set; }
    string StatusBarMessage { get; set; }
    void AppendBuildLog(string line);
    void RebuildProblemsList();
}

/// <summary>
/// 项目配置推送与项目检查编排：收集配置根、构建/推送项目配置、启动/取消/失效项目检查、
/// 处理检查进度与结果落盘到 ProjectInspectionStore，并刷新状态文本与项目筛选选项。
/// </summary>
public sealed class ProjectInspectionService(
    LspClient lspClient,
    LspDocumentSessionService lspDocumentSession,
    WorkspaceService workspaceService,
    IProjectInspectionHost host)
{
    private readonly ProjectInspectionStore _store = new();
    private CancellationTokenSource? _ctS;
    private string? _inspectionRoot;
    private string? _inspectionRunId;
    private int _inspectionGeneration;
    private long _configRevision;
    private bool _eventsAttached;

    public ProjectInspectionStore Store => _store;

    public long ConfigRevision => _configRevision;

    public bool IsInspecting => _ctS is { IsCancellationRequested: false };

    public void EnsureEventsAttached()
    {
        if (_eventsAttached) return;
        _eventsAttached = true;
        lspClient.ProjectInspectionProgressReceived += progress =>
        {
            if (progress.RunId is not null && !string.Equals(progress.RunId, _inspectionRunId, StringComparison.Ordinal))
            {
                return;
            }

            var update = () =>
            {
                if (_inspectionRoot is null) return;
                host.ProjectInspectionStatusText = progress.IsComplete
                    ? $"项目检查完成：{progress.Analyzed}/{progress.Total} 个文件"
                    : $"项目检查中：{progress.Processed}/{progress.Total}（已分析 {progress.Analyzed}，问题 {progress.Issues}）";
            };
            if (Dispatcher.UIThread.CheckAccess()) update();
            else Dispatcher.UIThread.Post(update);
        };
    }

    public IReadOnlyList<string> CollectConfiguredProjectRoots()
    {
        var roots = new List<string>();
        void Add(string? root)
        {
            if (string.IsNullOrWhiteSpace(root)) return;
            string full;
            try { full = Path.GetFullPath(root); }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { return; }
            if (!roots.Contains(full, OperatingSystem.IsMacOS() || OperatingSystem.IsWindows()
                    ? StringComparer.OrdinalIgnoreCase
                    : StringComparer.Ordinal))
            {
                roots.Add(full);
            }
        }

        Add(host.ActiveProjectContext.RootDirectory);
        Add(workspaceService.Current.RootDirectory);
        foreach (var tab in host.OpenTabs.Where(t => t.IsOld8File && !string.IsNullOrWhiteSpace(t.FilePath)))
        {
            try
            {
                Add(workspaceService.ResolveDocumentContext(tab.FilePath).RootDirectory);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
            {
                // 无法解析上下文的标签不阻塞其它根配置同步。
            }
        }

        return roots;
    }

    public object BuildProjectConfigurationPayload(IReadOnlyList<string> roots)
    {
        var editor = host.CurrentSettings.Editor;
        var items = roots.Select(root => new ProjectConfigurationItem(
            LspClient.ToDocumentUri(root),
            ProjectConfigurationPayloadBuilder.NormalizeMode(host.SelectedMode.ToString().ToLowerInvariant()),
            editor.ParameterHints,
            editor.InferredTypeHints,
            editor.CodeLensReferences,
            new Dictionary<string, string>(editor.DiagnosticRules, StringComparer.Ordinal),
            editor.DiagnosticsLevel)).ToList();
        return new { projects = items };
    }

    public async Task PushProjectConfigurationAsync()
    {
        if (!lspClient.IsRunning) return;
        var roots = CollectConfiguredProjectRoots();
        if (roots.Count == 0) return;
        var revision = (int)Interlocked.Increment(ref _configRevision);
        try
        {
            var payload = BuildProjectConfigurationPayload(roots);
            await lspClient.DidChangeConfigurationAsync(payload, revision);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            host.AppendBuildLog($"[LSP] 同步项目配置失败：{ex.Message}");
        }
    }

    public async Task InspectCurrentProjectAsync()
    {
        var root = host.ActiveProjectContext.RootDirectory ?? workspaceService.Current.RootDirectory;
        if (string.IsNullOrWhiteSpace(root))
        {
            host.ProjectInspectionStatusText = "未打开项目，无法执行项目检查。";
            host.StatusBarMessage = host.ProjectInspectionStatusText;
            return;
        }

        if (!lspClient.IsRunning)
        {
            await lspDocumentSession.EnsureStartedAsync(root);
        }

        if (!lspClient.IsRunning)
        {
            host.ProjectInspectionStatusText = "语言服务未连接，无法执行项目检查。";
            host.StatusBarMessage = host.ProjectInspectionStatusText;
            return;
        }

        await PushProjectConfigurationAsync();

        CancelProjectInspectionQuietly();
        var generation = ++_inspectionGeneration;
        var cts = new CancellationTokenSource();
        _ctS = cts;
        _inspectionRoot = root;
        var runId = $"inspect-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
        _inspectionRunId = runId;
        var mode = host.SelectedMode.ToString().ToLowerInvariant();
        host.ProjectInspectionStatusText = $"项目检查中：{root}（{mode}）";

        try
        {
            var result = await lspClient.RequestProjectInspectionAsync(
                new LspProjectInspectionRequest(LspClient.ToDocumentUri(root), runId),
                cts.Token);
            if (generation != _inspectionGeneration ||
                cts.IsCancellationRequested ||
                !lspClient.IsRunning ||
                !string.Equals(_inspectionRoot, root, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (result is null)
            {
                host.ProjectInspectionStatusText = "项目检查未返回结果。";
                return;
            }

            _store.ReplaceRoot(root, result);
            RefreshProjectFilterOptions();
            host.RebuildProblemsList();
            host.ProjectInspectionStatusText = _store.GetSummary(root)?.Describe(mode)
                ?? $"项目检查完成（{mode}）";
            host.StatusBarMessage = host.ProjectInspectionStatusText;
        }
        catch (OperationCanceledException)
        {
            if (generation == _inspectionGeneration)
            {
                host.ProjectInspectionStatusText = "项目检查已取消；已取消的部分不计为已检查。";
                host.StatusBarMessage = host.ProjectInspectionStatusText;
            }
        }
        catch (Exception ex) when (ex is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
            if (generation == _inspectionGeneration)
            {
                host.ProjectInspectionStatusText = $"项目检查失败：{ex.Message}";
            }
        }
        finally
        {
            if (ReferenceEquals(_ctS, cts))
            {
                _ctS = null;
            }

            cts.Dispose();
        }
    }

    public void CancelProjectInspection()
    {
        if (_ctS is null)
        {
            host.StatusBarMessage = "当前没有正在进行的项目检查。";
            return;
        }

        _inspectionRunId = null;
        _ctS.Cancel();
        host.ProjectInspectionStatusText = "正在取消项目检查…";
    }

    public void CancelProjectInspection(string message)
    {
        CancelProjectInspectionQuietly();
        _inspectionGeneration++;
        _store.ClearAll();
        RefreshProjectFilterOptions();
        host.RebuildProblemsList();
        host.ProjectInspectionStatusText = message;
    }

    public IReadOnlyList<(string FilePath, string Reason)> GetUninspectedProjectFiles(string? root = null)
    {
        root ??= _inspectionRoot ?? host.ActiveProjectContext.RootDirectory ?? workspaceService.Current.RootDirectory;
        return string.IsNullOrWhiteSpace(root) ? [] : _store.GetUninspected(root);
    }

    public void OnProjectRootOrModeInvalidated()
    {
        CancelProjectInspectionQuietly();
        _inspectionGeneration++;
        _store.ClearAll();
        RefreshProjectFilterOptions();
        host.RebuildProblemsList();
        host.ProjectInspectionStatusText = "项目检查结果已失效，请重新检查。";
    }

    public async Task RefreshProjectInspectionAfterBufferClosedAsync(DocumentTabViewModel tab)
    {
        if (!tab.IsOld8File || !lspClient.IsRunning) return;
        var root = host.ActiveProjectContext.RootDirectory ?? workspaceService.Current.RootDirectory;
        if (string.IsNullOrWhiteSpace(root) || _store.GetSummary(root) is null) return;
        await InspectCurrentProjectAsync();
    }

    private void CancelProjectInspectionQuietly()
    {
        if (_ctS is null) return;
        _inspectionRunId = null;
        _ctS.Cancel();
    }

    private void RefreshProjectFilterOptions()
    {
        var options = host.ProblemProjectFilterOptions;
        options.Clear();
        options.Add("全部");
        foreach (var issue in _store.GetAllIssues())
        {
            var name = Path.GetFileName(issue.RootDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.IsNullOrWhiteSpace(name) && !options.Contains(name))
            {
                options.Add(name);
            }
        }

        if (!options.Contains(host.ProblemProjectFilter))
        {
            host.ProblemProjectFilter = "全部";
        }
    }
}
