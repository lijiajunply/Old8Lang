using MediatR;
using Newtonsoft.Json;
using OmniSharp.Extensions.JsonRpc;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// <c>old8lang/ast</c> 请求参数（兼容 OmniSharp MediatR / Newtonsoft.Json 序列化）。
/// </summary>
public sealed class LspAstRequest : IRequest<AstSnapshotDto>
{
    [JsonProperty("uri")]
    public string Uri { get; set; } = "";

    [JsonProperty("documentVersion")]
    public int? DocumentVersion { get; set; }

    [JsonProperty("nodeId")]
    public string? NodeId { get; set; }

    [JsonProperty("maxDepth")]
    public int MaxDepth { get; set; } = 64;

    [JsonProperty("maxNodes")]
    public int MaxNodes { get; set; } = 20_000;

    [JsonProperty("preprocessorSignature")]
    public string? PreprocessorSignature { get; set; }
}

/// <summary>
/// <c>old8lang/ast</c> 扩展请求接口。
/// </summary>
[Method(ToolingProtocolConstants.LspAstMethod)]
public interface IAstHandler : IJsonRpcRequestHandler<LspAstRequest, AstSnapshotDto>
{
}

/// <summary>
/// 版本化 AST 查询处理器：复用 DocumentManager 同一版本的解析缓存，不执行用户代码。
/// </summary>
public sealed class AstHandler(DocumentManager documentManager) : IAstHandler
{
    public Task<AstSnapshotDto> Handle(LspAstRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Uri))
        {
            return Task.FromResult(AstSnapshotBuilder.Build(null, "", request.DocumentVersion));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var parseResult = documentManager.EnsureUpToDate(request.Uri, cancellationToken);
        var snapshot = AstSnapshotBuilder.Build(
            parseResult,
            request.Uri,
            request.DocumentVersion,
            request.MaxDepth,
            request.MaxNodes,
            request.PreprocessorSignature);

        return Task.FromResult(snapshot);
    }
}
