using System.Collections.ObjectModel;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>调用层次/类型层次会话编排所需的宿主状态与回调。</summary>
public interface ILspHierarchySessionHost
{
    DocumentTabViewModel? ActiveTab { get; }
    string HierarchyTitle { get; set; }
    string HierarchyStatusText { get; set; }
    ObservableCollection<HierarchyNodeViewModel> HierarchyRoots { get; }
    string StatusBarMessage { get; set; }
    int BottomTabIndex { get; set; }
    Task JumpToSourceAsync(string filePath, int line, int column);
    (LspRequestTicket Ticket, CancellationToken Token) BeginLspRequest(
        string feature, string filePath, int documentVersion);
    bool IsLspRequestCurrent(LspRequestTicket ticket, string filePath, int currentDocumentVersion);
    void CompleteLspRequest(LspRequestTicket ticket);
}

/// <summary>
/// 调用层次/类型层次会话编排：准备根节点、取消与代次控制、懒加载调用者/被调用者与父/子类型节点，
/// 并处理取消、失败与结果过期丢弃。
/// </summary>
public sealed class LspHierarchySessionService(
    ILspFeatureGateway lspFeatureGateway,
    ILspHierarchySessionHost host)
{
    private CancellationTokenSource? _hierarchyCts;
    private int _hierarchyGeneration;

    public Task ShowCallHierarchyAsync() => ShowHierarchyAsync(HierarchyKind.Call);

    public Task ShowTypeHierarchyAsync() => ShowHierarchyAsync(HierarchyKind.Type);

    public void ResetHierarchy(string status)
    {
        CancelHierarchyRequests();
        host.HierarchyRoots.Clear();
        host.HierarchyStatusText = status;
    }

    private async Task ShowHierarchyAsync(HierarchyKind kind)
    {
        host.BottomTabIndex = 7;
        var isCall = kind == HierarchyKind.Call;
        var featureLabel = isCall ? "调用层次" : "类型层次";
        host.HierarchyTitle = featureLabel;

        if (host.ActiveTab is not { } tab)
        {
            ResetHierarchy("请先打开 .old8 文档并将光标放在符号上。");
            return;
        }

        if (!tab.IsOld8File)
        {
            ResetHierarchy("仅支持 .old8 源码文档。");
            return;
        }

        if (!lspFeatureGateway.IsRequestAvailable)
        {
            ResetHierarchy($"语言服务器尚未连接，无法获取{featureLabel}。");
            return;
        }

        if (!lspFeatureGateway.SupportsHierarchy(isCall))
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
        var (ticket, coordinatorToken) = host.BeginLspRequest(
            isCall ? "callHierarchy" : "typeHierarchy",
            tab.FilePath,
            tab.DocumentVersion);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(requestToken, coordinatorToken);
        host.HierarchyRoots.Clear();
        host.HierarchyStatusText = $"正在获取{featureLabel}…";
        try
        {
            IReadOnlyList<LspHierarchyItem> items = isCall
                ? await lspFeatureGateway.PrepareCallHierarchyAsync(tab.FilePath, line, column, linked.Token)
                : await lspFeatureGateway.PrepareTypeHierarchyAsync(tab.FilePath, line, column, linked.Token);

            if (generation != _hierarchyGeneration || linked.IsCancellationRequested ||
                !host.IsLspRequestCurrent(ticket, tab.FilePath, tab.DocumentVersion))
            {
                return;
            }

            if (items.Count == 0)
            {
                host.HierarchyStatusText = isCall
                    ? "当前位置没有可用的调用层次（请将光标放在函数或方法名上）。"
                    : "当前位置没有可用的类型层次（请将光标放在类或接口名上）。";
                host.StatusBarMessage = host.HierarchyStatusText;
                return;
            }

            foreach (var item in items)
            {
                host.HierarchyRoots.Add(HierarchyNodeViewModel.Create(HierarchyTreeBuilder.CreateRoot(item, kind)));
            }

            var directionHint = isCall ? "调用者 / 被调用者" : "父类型 / 子类型";
            host.HierarchyStatusText = $"已定位 {items.Count} 个符号；展开节点加载{directionHint}，双击或 Enter 跳转到位置。";
        }
        catch (OperationCanceledException)
        {
            if (generation == _hierarchyGeneration)
            {
                host.HierarchyStatusText = $"已取消获取{featureLabel}。";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) {
            if (generation == _hierarchyGeneration)
            {
                host.HierarchyStatusText = $"获取{featureLabel}失败：{ex.Message}";
                host.StatusBarMessage = host.HierarchyStatusText;
            }
        }
        finally
        {
            host.CompleteLspRequest(ticket);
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.Text.Json.JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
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
        await host.JumpToSourceAsync(node.FilePath, node.Line, Math.Max(1, node.Column));
    }

    private void CancelHierarchyRequests()
    {
        _hierarchyGeneration++;
        if (_hierarchyCts is null) return;
        _hierarchyCts.Cancel();
        _hierarchyCts.Dispose();
        _hierarchyCts = null;
    }

    private Task<IReadOnlyList<LspCallHierarchyEdge>> RequestIncomingHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct) =>
        lspFeatureGateway.RequestIncomingHierarchyAsync(item, ct);

    private Task<IReadOnlyList<LspCallHierarchyEdge>> RequestOutgoingHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct) =>
        lspFeatureGateway.RequestOutgoingHierarchyAsync(item, ct);

    private Task<IReadOnlyList<LspHierarchyItem>> RequestSupertypesHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct) =>
        lspFeatureGateway.RequestSupertypesHierarchyAsync(item, ct);

    private Task<IReadOnlyList<LspHierarchyItem>> RequestSubtypesHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct) =>
        lspFeatureGateway.RequestSubtypesHierarchyAsync(item, ct);
}
