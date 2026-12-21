using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Services;

namespace Old8Lang.Tests.Integration.Ide;

/// <summary>测试用 LSP 功能网关：通过可配置委托替代真实语言服务器请求。</summary>
internal sealed class TestLspFeatureGateway : ILspFeatureGateway
{
    public bool RequestAvailable { get; set; } = true;
    public bool HierarchySupported { get; set; } = true;

    public Func<string, int, bool, CancellationToken, Task<IReadOnlyList<LspTextEdit>>>? Formatting { get; set; }

    public Func<string, LspRange, IReadOnlyList<LspDiagnostic>, IReadOnlyList<string>?, CancellationToken,
        Task<IReadOnlyList<LspCodeAction>>>? CodeActions { get; set; }

    public Func<string, int, int, string?, string?, CancellationToken, Task<LspChangeSignatureImpactResult?>>?
        ChangeSignatureImpact { get; set; }

    public Func<string, int, int, CancellationToken, Task<IReadOnlyList<LspHierarchyItem>>>?
        CallHierarchyPrepare { get; set; }

    public Func<string, int, int, CancellationToken, Task<IReadOnlyList<LspHierarchyItem>>>?
        TypeHierarchyPrepare { get; set; }

    public Func<LspHierarchyItem, CancellationToken, Task<IReadOnlyList<LspCallHierarchyEdge>>>?
        IncomingHierarchy { get; set; }

    public Func<LspHierarchyItem, CancellationToken, Task<IReadOnlyList<LspCallHierarchyEdge>>>?
        OutgoingHierarchy { get; set; }

    public Func<LspHierarchyItem, CancellationToken, Task<IReadOnlyList<LspHierarchyItem>>>?
        Supertypes { get; set; }

    public Func<LspHierarchyItem, CancellationToken, Task<IReadOnlyList<LspHierarchyItem>>>?
        Subtypes { get; set; }

    public bool IsRequestAvailable => RequestAvailable;

    public bool SupportsHierarchy(bool isCall) => HierarchySupported;

    public Task<IReadOnlyList<LspTextEdit>> RequestFormattingAsync(
        string filePath, int tabSize, bool insertSpaces, CancellationToken ct)
        => Formatting?.Invoke(filePath, tabSize, insertSpaces, ct)
           ?? Task.FromResult<IReadOnlyList<LspTextEdit>>([]);

    public Task<IReadOnlyList<LspCodeAction>> RequestCodeActionsAsync(
        string filePath, LspRange range, IReadOnlyList<LspDiagnostic> diagnostics,
        CancellationToken ct, IReadOnlyList<string>? only = null)
        => CodeActions?.Invoke(filePath, range, diagnostics, only, ct)
           ?? Task.FromResult<IReadOnlyList<LspCodeAction>>([]);

    public Task<LspChangeSignatureImpactResult?> RequestChangeSignatureImpactAsync(
        string filePath, int line, int character, string? parameterName, string? newName, CancellationToken ct)
        => ChangeSignatureImpact?.Invoke(filePath, line, character, parameterName, newName, ct)
           ?? Task.FromResult<LspChangeSignatureImpactResult?>(null);

    public Task<IReadOnlyList<LspHierarchyItem>> PrepareCallHierarchyAsync(
        string filePath, int line, int character, CancellationToken ct)
        => CallHierarchyPrepare?.Invoke(filePath, line, character, ct)
           ?? Task.FromResult<IReadOnlyList<LspHierarchyItem>>([]);

    public Task<IReadOnlyList<LspHierarchyItem>> PrepareTypeHierarchyAsync(
        string filePath, int line, int character, CancellationToken ct)
        => TypeHierarchyPrepare?.Invoke(filePath, line, character, ct)
           ?? Task.FromResult<IReadOnlyList<LspHierarchyItem>>([]);

    public Task<IReadOnlyList<LspCallHierarchyEdge>> RequestIncomingHierarchyAsync(
        LspHierarchyItem item, CancellationToken ct)
        => IncomingHierarchy?.Invoke(item, ct)
           ?? Task.FromResult<IReadOnlyList<LspCallHierarchyEdge>>([]);

    public Task<IReadOnlyList<LspCallHierarchyEdge>> RequestOutgoingHierarchyAsync(
        LspHierarchyItem item, CancellationToken ct)
        => OutgoingHierarchy?.Invoke(item, ct)
           ?? Task.FromResult<IReadOnlyList<LspCallHierarchyEdge>>([]);

    public Task<IReadOnlyList<LspHierarchyItem>> RequestSupertypesHierarchyAsync(
        LspHierarchyItem item, CancellationToken ct)
        => Supertypes?.Invoke(item, ct)
           ?? Task.FromResult<IReadOnlyList<LspHierarchyItem>>([]);

    public Task<IReadOnlyList<LspHierarchyItem>> RequestSubtypesHierarchyAsync(
        LspHierarchyItem item, CancellationToken ct)
        => Subtypes?.Invoke(item, ct)
           ?? Task.FromResult<IReadOnlyList<LspHierarchyItem>>([]);
}
