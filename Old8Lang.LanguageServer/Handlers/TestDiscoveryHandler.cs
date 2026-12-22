using MediatR;
using Newtonsoft.Json;
using OmniSharp.Extensions.JsonRpc;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Testing;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary><c>old8lang/discoverTests</c> 请求：只做静态发现，不执行源码。</summary>
public sealed class LspTestDiscoveryRequest : IRequest<LspTestDiscoveryResponse>
{
    [JsonProperty("uri")]
    public string Uri { get; set; } = "";

    /// <summary>测试入口文件的项目相对路径或绝对路径（uri 为空时使用）</summary>
    [JsonProperty("path")]
    public string? Path { get; set; }
}

/// <summary>静态发现的测试用例（位置为 LSP 0-based 行号、0-based 列号）</summary>
public sealed class LspDiscoveredTestCase
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("suite")]
    public string Suite { get; set; } = "";

    [JsonProperty("name")]
    public string Name { get; set; } = "";

    [JsonProperty("line")]
    public int Line { get; set; }

    [JsonProperty("column")]
    public int Column { get; set; }

    [JsonProperty("endLine")]
    public int EndLine { get; set; }

    [JsonProperty("endColumn")]
    public int EndColumn { get; set; }

    [JsonProperty("suiteLine")]
    public int SuiteLine { get; set; }

    [JsonProperty("suiteColumn")]
    public int SuiteColumn { get; set; }
}

public sealed class LspTestDiscoveryResponse
{
    [JsonProperty("file")]
    public string File { get; set; } = "";

    [JsonProperty("projectRoot")]
    public string? ProjectRoot { get; set; }

    [JsonProperty("cases")]
    public List<LspDiscoveredTestCase> Cases { get; set; } = [];
}

[Method("old8lang/discoverTests")]
public interface ILspTestDiscoveryHandler : IJsonRpcRequestHandler<LspTestDiscoveryRequest, LspTestDiscoveryResponse>
{
}

public sealed class TestDiscoveryHandler(DocumentManager documentManager) : ILspTestDiscoveryHandler
{
    public Task<LspTestDiscoveryResponse> Handle(
        LspTestDiscoveryRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var filePath = ResolveFilePath(request);
        if (filePath == null)
        {
            return Task.FromResult(new LspTestDiscoveryResponse());
        }

        string? code = null;
        var uri = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(filePath).ToString();
        var document = documentManager.GetDocument(uri);
        if (document != null)
        {
            code = document.Text;
        }
        else if (File.Exists(filePath))
        {
            code = File.ReadAllText(filePath);
        }

        if (code == null)
        {
            return Task.FromResult(new LspTestDiscoveryResponse
            {
                File = filePath
            });
        }

        var projectRoot = FindProjectRoot(filePath);
        var relativePath = projectRoot != null
            ? Path.GetRelativePath(projectRoot, filePath).Replace('\\', '/')
            : Path.GetFileName(filePath);
        var candidates = TestDiscovery.Discover(code, filePath);

        var cases = new List<LspDiscoveredTestCase>(candidates.Count);
        foreach (var candidate in candidates)
        {
            var line = Math.Max(0, candidate.CasePosition.Line - 1);
            cases.Add(new LspDiscoveredTestCase
            {
                Id = TestDiscovery.BuildCaseId(relativePath, candidate),
                Suite = candidate.SuiteName,
                Name = candidate.CaseName,
                Line = line,
                Column = Math.Max(0, candidate.CasePosition.Column),
                EndLine = line,
                EndColumn = Math.Max(0, candidate.CasePosition.Column) + candidate.CaseName.Length,
                SuiteLine = Math.Max(0, candidate.SuitePosition.Line - 1),
                SuiteColumn = Math.Max(0, candidate.SuitePosition.Column)
            });
        }

        return Task.FromResult(new LspTestDiscoveryResponse
        {
            File = filePath,
            ProjectRoot = projectRoot,
            Cases = cases
        });
    }

    private string? ResolveFilePath(LspTestDiscoveryRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.Uri))
        {
            try
            {
                var parsed = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.From(request.Uri);
                var path = parsed.GetFileSystemPath();
                if (!string.IsNullOrWhiteSpace(path))
                {
                    return Path.GetFullPath(path);
                }
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 退回 path 字段
            }
        }

        if (!string.IsNullOrWhiteSpace(request.Path))
        {
            try
            {
                return Path.GetFullPath(request.Path!);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                return null;
            }
        }

        return null;
    }

    private static string? FindProjectRoot(string filePath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        for (var i = 0; i < 12 && !string.IsNullOrEmpty(directory); i++)
        {
            if (File.Exists(Path.Combine(directory, "o8package.json")))
            {
                return directory;
            }

            var parent = Directory.GetParent(directory)?.FullName;
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, directory, StringComparison.Ordinal))
            {
                break;
            }

            directory = parent;
        }

        return null;
    }
}
