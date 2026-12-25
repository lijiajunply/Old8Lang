using MediatR;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.JsonRpc;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using Old8Lang.LanguageServer.Services;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// <c>workspace/didChangeConfiguration</c> 通知：按项目根保存模式、规则级别等配置。
/// 配置变化后立即按新配置重新分析所有打开文档并重新发布诊断，撤销旧模式产生的问题。
/// </summary>
public sealed class WorkspaceConfigurationNotification : IRequest
{
    [JsonProperty("settings")]
    public JToken? Settings { get; set; }

    [JsonProperty("configRevision")]
    public int? ConfigRevision { get; set; }

    [JsonProperty("configurationRevision")]
    public int? ConfigurationRevision
    {
        set
        {
            if (ConfigRevision is null)
            {
                ConfigRevision = value;
            }
        }
    }
}

[Method("workspace/didChangeConfiguration")]
public interface IDidChangeConfigurationHandler
    : IJsonRpcNotificationHandler<WorkspaceConfigurationNotification>
{
}

public sealed class DidChangeConfigurationHandler(
    DocumentManager documentManager,
    WorkspaceConfigurationStore configurationStore,
    ILanguageServerFacade? languageServer = null,
    DiagnosticsPublisher? publisher = null)
    : IDidChangeConfigurationHandler
{
    private readonly DiagnosticsPublisher _publisher = publisher ?? new DiagnosticsPublisher(documentManager, languageServer);

    public Task<Unit> Handle(
        WorkspaceConfigurationNotification request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        configurationStore.Apply(request.Settings, request.ConfigRevision);

        foreach (var result in documentManager.ReanalyzeOpenDocuments(cancellationToken))
        {
            _publisher.Publish(result.Uri, result);
        }

        return Unit.Task;
    }
}
