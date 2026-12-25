using System.Collections.Concurrent;
using Old8Lang.LanguageServer.Dsl;
using Old8Lang.LanguageServer.Models;
using Old8Lang.ProjectManagement;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;
using LspDiagnosticSeverity = OmniSharp.Extensions.LanguageServer.Protocol.Models.DiagnosticSeverity;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 发布诊断的唯一出口。普通诊断立即发布；DSL 插件的结果到达后与普通诊断合并，整体重新发布
/// </summary>
public sealed class DiagnosticsPublisher : IDisposable
{
    private readonly DocumentManager _documents;
    private readonly ILanguageServerFacade? _server;
    private readonly DslEditorService? _dsl;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _pending = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IReadOnlyList<DslConfigProblem>> _manifestProblems = new(StringComparer.Ordinal);
    private readonly Lock _sendGate = new();

    public DiagnosticsPublisher(DocumentManager documents, ILanguageServerFacade? server, DslEditorService? dsl = null)
    {
        _documents = documents;
        _server = server;
        _dsl = dsl;
        if (dsl is not null)
        {
            dsl.ConfigurationChanged += RefreshDsl;
            dsl.HostReady += RefreshSemanticTokens;
            dsl.Warning += ShowWarning;
        }
    }

    public void Publish(string uri, DocumentParseResult result)
    {
        CancelPending(uri);
        if (_server is null)
        {
            return;
        }

        var regions = _dsl is null ? [] : DslRegion.Find(result);
        if (regions.Count == 0)
        {
            Send(uri, result, []);
            return;
        }

        var (known, isComplete) = _dsl!.GetKnown(uri, regions);
        Send(uri, result, known);
        PublishManifest(uri);
        if (!isComplete)
        {
            var cancellation = _pending[uri] = new CancellationTokenSource();
            _ = AnalyzeAsync(uri, result, regions, cancellation.Token);
        }
    }

    /// <summary>重新检查文档中的 DSL，用于保存后引用的文件可能已经变化的情况</summary>
    public void RefreshDsl(string uri)
    {
        if (_dsl is not null && _documents.GetDocument(uri) is { } document && DslRegion.Find(document).Count > 0)
        {
            _dsl.Forget(uri);
            Publish(uri, document);
        }
    }

    /// <summary>重新发布全部含 DSL 的打开文档，用于信任状态或插件变化</summary>
    public void RefreshDsl()
    {
        foreach (var (uri, document) in _documents.GetAllDocuments().ToArray())
        {
            if (DslRegion.Find(document).Count > 0)
            {
                Publish(uri, document);
            }
        }

        RefreshSemanticTokens();
    }

    public void Clear(string uri)
    {
        CancelPending(uri);
        _dsl?.Forget(uri);
        lock (_sendGate)
        {
            Send(DocumentUri.From(uri), null, []);
        }
    }

    private async Task AnalyzeAsync(string uri, DocumentParseResult result, List<DslRegion> regions, CancellationToken token)
    {
        try
        {
            var items = await _dsl!.AnalyzeAsync(uri, regions, token).ConfigureAwait(false);
            if (!token.IsCancellationRequested)
            {
                Send(uri, result, items);
                PublishManifest(uri);
            }
        }
        catch (OperationCanceledException)
        {
            // 已有更新的版本
        }
    }

    private void Send(string uri, DocumentParseResult result, IReadOnlyList<DiagnosticInfo> extra)
    {
        lock (_sendGate)
        {
            // 最后一道版本检查：丢弃落后于最新版本或已关闭文档的迟到结果
            if (!_documents.IsLatestVersion(uri, result))
            {
                return;
            }

            var lines = result.Diagnostics.Count + extra.Count == 0 ? [] : result.Text.Split('\n');
            Send(DocumentUri.From(uri), result.DocumentVersion,
                result.Diagnostics.Concat(extra).Select(item => ToLsp(item, DiagnosticRangeMapper.GetRange(lines, item))));
        }
    }

    private void Send(DocumentUri uri, int? version, IEnumerable<Diagnostic> diagnostics) =>
        _server?.TextDocument.PublishDiagnostics(new PublishDiagnosticsParams
        {
            Uri = uri,
            Version = version,
            Diagnostics = new Container<Diagnostic>(diagnostics)
        });

    private static Diagnostic ToLsp(DiagnosticInfo item, Range range) => new()
    {
        Severity = (LspDiagnosticSeverity)(int)item.Severity,
        Range = range,
        Message = item.Message,
        Source = item.Source,
        Code = string.IsNullOrEmpty(item.Code) ? (DiagnosticCode?)null : new DiagnosticCode(item.Code)
    };

    /// <summary>插件配置的问题显示在 o8package.json 中对应的包名处；没有变化时不重复发布</summary>
    private void PublishManifest(string uri)
    {
        if (_dsl?.GetConfigurationProblems(uri) is not { } configuration)
        {
            return;
        }

        lock (_sendGate)
        {
            var previous = _manifestProblems.GetValueOrDefault(configuration.Root) ?? [];
            if (previous.SequenceEqual(configuration.Problems))
            {
                return;
            }

            _manifestProblems[configuration.Root] = configuration.Problems;
            var path = Path.Combine(configuration.Root, ProjectConfig.FileName);
            var lines = File.Exists(path) ? File.ReadAllText(path).Split('\n') : [];
            Send(DocumentUri.FromFileSystemPath(path), null, configuration.Problems.Select(problem => ToLsp(
                new DiagnosticInfo
                {
                    Severity = Models.DiagnosticSeverity.Error,
                    Message = problem.Message,
                    Line = 1,
                    Column = 0,
                    Source = "old8lang-dsl"
                },
                FindPackage(lines, problem.PackageId))));
        }
    }

    private static Range FindPackage(string[] lines, string packageId)
    {
        var quoted = $"\"{packageId}\"";
        for (var line = 0; line < lines.Length; line++)
        {
            var column = lines[line].Contains("packageId", StringComparison.Ordinal)
                ? lines[line].IndexOf(quoted, StringComparison.Ordinal)
                : -1;
            if (column >= 0)
            {
                return new Range(line, column, line, column + quoted.Length);
            }
        }

        return new Range(0, 0, 0, 0);
    }

    private void RefreshSemanticTokens()
    {
        if (_server?.ClientSettings?.Capabilities?.Workspace?.SemanticTokens.Value?.RefreshSupport == true)
        {
            _ = _server.SendRequest("workspace/semanticTokens/refresh").ReturningVoid(CancellationToken.None);
        }
    }

    private void ShowWarning(string message) => _server?.SendNotification("window/showMessage", new ShowMessageParams
    {
        Type = MessageType.Warning,
        Message = message
    });

    private void CancelPending(string uri)
    {
        if (_pending.TryRemove(uri, out var previous))
        {
            previous.Cancel();
        }
    }

    public void Dispose()
    {
        foreach (var uri in _pending.Keys)
        {
            CancelPending(uri);
        }
    }
}
