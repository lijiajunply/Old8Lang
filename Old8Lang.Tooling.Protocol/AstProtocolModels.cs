namespace Old8Lang.Tooling.Protocol;

/// <summary>
/// LSP 扩展请求 <c>old8lang/ast</c> 的请求参数。
/// </summary>
public sealed record AstQueryRequestDto(
    string Uri,
    int? DocumentVersion = null,
    string? NodeId = null,
    int MaxDepth = 64,
    int MaxNodes = 20_000,
    string? PreprocessorSignature = null);

/// <summary>
/// 版本化 AST 快照。
/// </summary>
public sealed record AstSnapshotDto(
    string ProtocolVersion,
    string Uri,
    int? DocumentVersion,
    long InternalVersion,
    string Status,
    string? StatusMessage,
    string? PreprocessorSignature,
    AstNodeDto? Root,
    IReadOnlyList<ToolingDiagnosticDto> Diagnostics,
    int NodeCount,
    bool Truncated);

/// <summary>
/// AST 树节点 DTO。节点身份 <see cref="NodeId"/> 仅在当前快照内有效。
/// </summary>
public sealed record AstNodeDto(
    string NodeId,
    string Kind,
    string Label,
    string? Summary,
    IReadOnlyDictionary<string, string> Properties,
    SourceLocationDto? Location,
    IReadOnlyList<AstNodeDto> Children,
    int TotalChildCount,
    bool Truncated = false);
