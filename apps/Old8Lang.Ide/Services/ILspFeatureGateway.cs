using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Ide.Services;

/// <summary>
/// LSP 功能网关：集中封装 IDE 视图模型依赖的格式化、代码操作、签名影响与层次查询请求，
/// 便于在测试中通过构造函数注入替身，而无需暴露可写的委托覆盖钩子。
/// </summary>
public interface ILspFeatureGateway
{
    /// <summary>当前网关是否可以接受请求（默认实现要求语言服务器已连接）。</summary>
    bool IsRequestAvailable { get; }

    /// <summary>语言服务器是否支持指定层次视图（调用层次或类型层次）。</summary>
    bool SupportsHierarchy(bool isCall);

    Task<IReadOnlyList<LspTextEdit>> RequestFormattingAsync(
        string filePath,
        int tabSize,
        bool insertSpaces,
        CancellationToken ct);

    Task<IReadOnlyList<LspCodeAction>> RequestCodeActionsAsync(
        string filePath,
        LspRange range,
        IReadOnlyList<LspDiagnostic> diagnostics,
        CancellationToken ct,
        IReadOnlyList<string>? only = null);

    Task<LspChangeSignatureImpactResult?> RequestChangeSignatureImpactAsync(
        string filePath,
        int line,
        int character,
        string? parameterName,
        string? newName,
        CancellationToken ct);

    Task<IReadOnlyList<LspHierarchyItem>> PrepareCallHierarchyAsync(
        string filePath,
        int line,
        int character,
        CancellationToken ct);

    Task<IReadOnlyList<LspHierarchyItem>> PrepareTypeHierarchyAsync(
        string filePath,
        int line,
        int character,
        CancellationToken ct);

    Task<IReadOnlyList<LspCallHierarchyEdge>> RequestIncomingHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct);

    Task<IReadOnlyList<LspCallHierarchyEdge>> RequestOutgoingHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct);

    Task<IReadOnlyList<LspHierarchyItem>> RequestSupertypesHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct);

    Task<IReadOnlyList<LspHierarchyItem>> RequestSubtypesHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct);
}

/// <summary>基于真实 <see cref="LspClient"/> 的默认功能网关。</summary>
public sealed class LspClientFeatureGateway(
    LspClient lspClient,
    Func<bool, bool>? abilityChecker = null) : ILspFeatureGateway
{
    public bool IsRequestAvailable => lspClient.IsRunning;

    public bool SupportsHierarchy(bool isCall) => abilityChecker?.Invoke(isCall) ?? true;

    public Task<IReadOnlyList<LspTextEdit>> RequestFormattingAsync(
        string filePath,
        int tabSize,
        bool insertSpaces,
        CancellationToken ct)
        => lspClient.RequestFormattingAsync(filePath, tabSize, insertSpaces, ct);

    public Task<IReadOnlyList<LspCodeAction>> RequestCodeActionsAsync(
        string filePath,
        LspRange range,
        IReadOnlyList<LspDiagnostic> diagnostics,
        CancellationToken ct,
        IReadOnlyList<string>? only = null)
        => lspClient.RequestCodeActionsAsync(filePath, range, diagnostics, ct, only);

    public Task<LspChangeSignatureImpactResult?> RequestChangeSignatureImpactAsync(
        string filePath,
        int line,
        int character,
        string? parameterName,
        string? newName,
        CancellationToken ct)
        => lspClient.RequestChangeSignatureImpactAsync(filePath, line, character, parameterName, newName, ct);

    public Task<IReadOnlyList<LspHierarchyItem>> PrepareCallHierarchyAsync(
        string filePath,
        int line,
        int character,
        CancellationToken ct)
        => lspClient.RequestCallHierarchyAsync(filePath, line, character, ct);

    public Task<IReadOnlyList<LspHierarchyItem>> PrepareTypeHierarchyAsync(
        string filePath,
        int line,
        int character,
        CancellationToken ct)
        => lspClient.RequestTypeHierarchyAsync(filePath, line, character, ct);

    public Task<IReadOnlyList<LspCallHierarchyEdge>> RequestIncomingHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct)
        => lspClient.RequestIncomingCallEdgesAsync(item, ct);

    public Task<IReadOnlyList<LspCallHierarchyEdge>> RequestOutgoingHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct)
        => lspClient.RequestOutgoingCallEdgesAsync(item, ct);

    public Task<IReadOnlyList<LspHierarchyItem>> RequestSupertypesHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct)
        => lspClient.RequestSupertypesAsync(item, ct);

    public Task<IReadOnlyList<LspHierarchyItem>> RequestSubtypesHierarchyAsync(
        LspHierarchyItem item,
        CancellationToken ct)
        => lspClient.RequestSubtypesAsync(item, ct);
}
