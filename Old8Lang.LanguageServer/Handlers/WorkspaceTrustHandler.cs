using MediatR;
using Newtonsoft.Json;
using OmniSharp.Extensions.JsonRpc;
using Old8Lang.LanguageServer.Dsl;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 编辑器告知使用者信任的目录，每次发送完整列表。没有收到时一律视为未信任
/// </summary>
/// <remarks>
/// 使用单独的通知，而不是放在 <c>workspace/didChangeConfiguration</c> 中：配置可能来自项目目录，项目不能声明自己可信。
/// </remarks>
[Method(ToolingProtocolConstants.LspWorkspaceTrustMethod)]
public sealed class WorkspaceTrustNotification : IRequest
{
    /// <summary>目录的路径或 URI</summary>
    [JsonProperty("trustedRoots")]
    public string[] TrustedRoots { get; set; } = [];
}

[Method(ToolingProtocolConstants.LspWorkspaceTrustMethod)]
public interface IWorkspaceTrustHandler : IJsonRpcNotificationHandler<WorkspaceTrustNotification>
{
}

public sealed class WorkspaceTrustHandler(DslEditorService dsl, DiagnosticsPublisher publisher) : IWorkspaceTrustHandler
{
    public Task<Unit> Handle(WorkspaceTrustNotification request, CancellationToken cancellationToken)
    {
        dsl.SetTrustedRoots(request.TrustedRoots ?? []);
        publisher.RefreshDsl();
        return Unit.Task;
    }
}
