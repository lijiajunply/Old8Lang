using MediatR;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.JsonRpc;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using Old8Lang.LanguageServer.Models;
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
    ILanguageServerFacade? languageServer = null)
    : IDidChangeConfigurationHandler
{
    public Task<Unit> Handle(
        WorkspaceConfigurationNotification request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        configurationStore.Apply(request.Settings, request.ConfigRevision);

        var results = documentManager.ReanalyzeOpenDocuments(cancellationToken);
        if (languageServer != null)
        {
            foreach (var result in results)
            {
                Publish(languageServer, result);
            }
        }

        return Unit.Task;
    }

    private static void Publish(ILanguageServerFacade facade, DocumentParseResult result)
    {
        var lines = result.Diagnostics.Count == 0 ? [] : result.Text.Split('\n');
        var diagnostics = result.Diagnostics.Select(diagnostic =>
        {
            var range = DiagnosticRangeMapper.GetRange(lines, diagnostic);
            return new Diagnostic
            {
                Severity = (OmniSharp.Extensions.LanguageServer.Protocol.Models.DiagnosticSeverity)(int)diagnostic.Severity,
                Range = range,
                Message = diagnostic.Message,
                Source = diagnostic.Source,
                Code = string.IsNullOrEmpty(diagnostic.Code) ? (DiagnosticCode?)null : new DiagnosticCode(diagnostic.Code)
            };
        }).ToArray();

        facade.TextDocument.PublishDiagnostics(new PublishDiagnosticsParams
        {
            Uri = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.From(result.Uri),
            Version = result.DocumentVersion,
            Diagnostics = new Container<Diagnostic>(diagnostics)
        });
    }
}
