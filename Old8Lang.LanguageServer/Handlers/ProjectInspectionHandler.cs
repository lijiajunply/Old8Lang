using MediatR;
using Newtonsoft.Json;
using OmniSharp.Extensions.JsonRpc;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using Old8Lang.LanguageServer.Services;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary><c>old8lang/inspectProject</c> 请求：按需只读检查一个项目根下的 .old8 文件。</summary>
public sealed class ProjectInspectionRequest : IRequest<ProjectInspectionResponse>
{
    [JsonProperty("rootUri")]
    public string? RootUri { get; set; }

    [JsonProperty("root")]
    public string? Root { get; set; }

    [JsonProperty("runId")]
    public string? RunId { get; set; }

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

    [JsonProperty("fileBudget")]
    public int FileBudget { get; set; }

    [JsonProperty("chunkSize")]
    public int ChunkSize { get; set; }

    [JsonProperty("scope")]
    public string? Scope { get; set; }
}

public sealed class ProjectInspectionPosition
{
    [JsonProperty("line")]
    public int Line { get; set; }

    [JsonProperty("character")]
    public int Character { get; set; }
}

public sealed class ProjectInspectionRange
{
    [JsonProperty("start")]
    public ProjectInspectionPosition Start { get; set; } = new();

    [JsonProperty("end")]
    public ProjectInspectionPosition End { get; set; } = new();
}

public sealed class ProjectInspectionDiagnostic
{
    [JsonProperty("range")]
    public ProjectInspectionRange Range { get; set; } = new();

    [JsonProperty("severity")]
    public int Severity { get; set; }

    [JsonProperty("code")]
    public string? Code { get; set; }

    [JsonProperty("source")]
    public string? Source { get; set; }

    [JsonProperty("message")]
    public string Message { get; set; } = "";
}

public sealed class ProjectInspectionFileIssues
{
    [JsonProperty("uri")]
    public string Uri { get; set; } = "";

    [JsonProperty("fromOpenBuffer")]
    public bool FromOpenBuffer { get; set; }

    [JsonProperty("diagnostics")]
    public List<ProjectInspectionDiagnostic> Diagnostics { get; set; } = [];
}

public sealed class ProjectInspectionSkippedFile
{
    [JsonProperty("uri")]
    public string Uri { get; set; } = "";

    [JsonProperty("reason")]
    public string Reason { get; set; } = "";
}

public sealed class ProjectInspectionResponse
{
    [JsonProperty("rootUri")]
    public string RootUri { get; set; } = "";

    [JsonProperty("runId")]
    public string? RunId { get; set; }

    [JsonProperty("snapshotId")]
    public string SnapshotId { get; set; } = "";

    [JsonProperty("configRevision")]
    public int ConfigRevision { get; set; }

    [JsonProperty("mode")]
    public string? Mode { get; set; }

    [JsonProperty("fileBudget")]
    public int FileBudget { get; set; }

    [JsonProperty("scanned")]
    public int Scanned { get; set; }

    [JsonProperty("analyzed")]
    public int Analyzed { get; set; }

    [JsonProperty("skipped")]
    public int Skipped { get; set; }

    [JsonProperty("failed")]
    public int Failed { get; set; }

    [JsonProperty("pending")]
    public int Pending { get; set; }

    [JsonProperty("total")]
    public int Total { get; set; }

    [JsonProperty("isPartial")]
    public bool IsPartial { get; set; }

    [JsonProperty("isCancelled")]
    public bool IsCancelled { get; set; }

    [JsonProperty("issues")]
    public List<ProjectInspectionFileIssues> Issues { get; set; } = [];

    [JsonProperty("skippedFiles")]
    public List<ProjectInspectionSkippedFile> SkippedFiles { get; set; } = [];

    [JsonProperty("failedFiles")]
    public List<ProjectInspectionSkippedFile> FailedFiles { get; set; } = [];
}

public sealed class ProjectInspectionProgress
{
    [JsonProperty("runId")]
    public string? RunId { get; set; }

    [JsonProperty("snapshotId")]
    public string SnapshotId { get; set; } = "";

    [JsonProperty("processed")]
    public int Processed { get; set; }

    [JsonProperty("total")]
    public int Total { get; set; }

    [JsonProperty("analyzed")]
    public int Analyzed { get; set; }

    [JsonProperty("issues")]
    public int Issues { get; set; }

    [JsonProperty("isComplete")]
    public bool IsComplete { get; set; }
}

[Method("old8lang/inspectProject")]
public interface IProjectInspectionHandler
    : IJsonRpcRequestHandler<ProjectInspectionRequest, ProjectInspectionResponse>
{
}

public sealed class ProjectInspectionHandler(
    DocumentManager documentManager,
    WorkspaceIndex workspaceIndex,
    WorkspaceConfigurationStore configurationStore,
    ILanguageServerFacade? languageServer = null) : IProjectInspectionHandler
{
    private const int DefaultFileBudget = 2000;
    private const int DefaultChunkSize = 100;
    private const long MaxFileBytes = 2 * 1024 * 1024;

    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "node_modules", ".git", ".vs", ".vscode", ".idea", "out", "dist"
    };

    public Task<ProjectInspectionResponse> Handle(
        ProjectInspectionRequest request,
        CancellationToken cancellationToken)
    {
        var rootPath = ResolveRootPath(request);
        var rootUri = string.IsNullOrEmpty(rootPath)
            ? ""
            : DocumentUri.FromFileSystemPath(rootPath).ToString();
        var snapshotId = Guid.NewGuid().ToString("N");
        var budget = request.FileBudget > 0 ? request.FileBudget : DefaultFileBudget;
        var chunkSize = request.ChunkSize > 0 ? request.ChunkSize : DefaultChunkSize;
        var effectiveConfig = string.IsNullOrEmpty(rootPath)
            ? null
            : configurationStore.GetForUri(rootUri, workspaceIndex.Roots);
        var response = new ProjectInspectionResponse
        {
            RootUri = rootUri,
            RunId = request.RunId,
            SnapshotId = snapshotId,
            ConfigRevision = effectiveConfig?.ConfigRevision ?? configurationStore.Revision,
            Mode = effectiveConfig?.Mode,
            FileBudget = budget
        };

        if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath))
        {
            response.IsPartial = false;
            return Task.FromResult(response);
        }

        var candidates = new List<InspectionCandidate>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectOpenDocuments(rootPath, candidates, seenPaths);
        CollectDiskFiles(rootPath, candidates, seenPaths, response);

        response.Total = candidates.Count;
        var processed = 0;

        try
        {
            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (response.Analyzed + response.Failed >= budget)
                {
                    break;
                }

                processed++;
                AnalyzeCandidate(candidate, response, cancellationToken);
                if (processed % chunkSize == 0)
                {
                    NotifyProgress(request.RunId, snapshotId, processed, response, false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            response.IsCancelled = true;
        }

        response.Pending = Math.Max(0, response.Total - response.Analyzed - response.Failed - response.Skipped);
        response.IsPartial = response.IsCancelled || response.Pending > 0 || response.Total > response.Analyzed + response.Failed + response.Skipped;
        NotifyProgress(request.RunId, snapshotId, processed, response, true);
        return Task.FromResult(response);
    }

    private void AnalyzeCandidate(
        InspectionCandidate candidate,
        ProjectInspectionResponse response,
        CancellationToken cancellationToken)
    {
        string? text = candidate.OpenText;
        if (text == null)
        {
            try
            {
                if (candidate.Size > MaxFileBytes)
                {
                    response.Skipped++;
                    response.SkippedFiles.Add(new ProjectInspectionSkippedFile
                    {
                        Uri = candidate.Uri,
                        Reason = "too-large"
                    });
                    return;
                }

                text = File.ReadAllText(candidate.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                response.Failed++;
                response.FailedFiles.Add(new ProjectInspectionSkippedFile
                {
                    Uri = candidate.Uri,
                    Reason = ex.GetType().Name
                });
                return;
            }
        }

        try
        {
            var parsed = documentManager.ParseForInspection(candidate.Uri, text, cancellationToken);
            response.Analyzed++;
            response.Scanned++;
            if (parsed.Diagnostics.Count > 0)
            {
                var lines = parsed.Text.Split('\n');
                var issues = new ProjectInspectionFileIssues
                {
                    Uri = candidate.Uri,
                    FromOpenBuffer = candidate.OpenText != null
                };
                foreach (var diagnostic in parsed.Diagnostics)
                {
                    var range = DiagnosticRangeMapper.GetRange(lines, diagnostic);
                    issues.Diagnostics.Add(new ProjectInspectionDiagnostic
                    {
                        Range = new ProjectInspectionRange
                        {
                            Start = new ProjectInspectionPosition
                            {
                                Line = range.Start.Line,
                                Character = range.Start.Character
                            },
                            End = new ProjectInspectionPosition
                            {
                                Line = range.End.Line,
                                Character = range.End.Character
                            }
                        },
                        Severity = (int)diagnostic.Severity,
                        Code = diagnostic.Code,
                        Source = diagnostic.Source,
                        Message = diagnostic.Message
                    });
                }

                response.Issues.Add(issues);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is Error.Old8Exception or InvalidOperationException or ArgumentException)
        {
            response.Failed++;
            response.FailedFiles.Add(new ProjectInspectionSkippedFile
            {
                Uri = candidate.Uri,
                Reason = ex.GetType().Name
            });
        }
    }

    private void NotifyProgress(
        string? runId,
        string snapshotId,
        int processed,
        ProjectInspectionResponse response,
        bool isComplete)
    {
        if (languageServer == null)
        {
            return;
        }

        languageServer.SendNotification("old8lang/inspectProject/progress", new ProjectInspectionProgress
        {
            RunId = runId,
            SnapshotId = snapshotId,
            Processed = processed,
            Total = response.Total,
            Analyzed = response.Analyzed,
            Issues = response.Issues.Count,
            IsComplete = isComplete
        });
    }

    private string ResolveRootPath(ProjectInspectionRequest request)
    {
        var raw = !string.IsNullOrWhiteSpace(request.RootUri)
            ? request.RootUri
            : request.Root;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return workspaceIndex.Roots.FirstOrDefault() ?? "";
        }

        if (raw.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return DocumentUri.From(raw).GetFileSystemPath();
            }
            catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
                return raw;
            }
        }

        try
        {
            return Path.GetFullPath(raw);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return raw;
        }
    }

    private void CollectOpenDocuments(
        string rootPath,
        List<InspectionCandidate> candidates,
        HashSet<string> seenPaths)
    {
        foreach (var (uri, document) in documentManager.GetAllDocuments())
        {
            if (!TryGetPath(uri, out var path) || !ProjectContextResolver.IsPathWithin(path, rootPath))
            {
                continue;
            }

            if (!path.EndsWith(".old8", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relative = Path.GetRelativePath(rootPath, path);
            var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (segments.Any(segment => IgnoredDirectories.Contains(segment)) ||
                segments.Any(segment => string.Equals(segment, "packages", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (!seenPaths.Add(path))
            {
                continue;
            }

            candidates.Add(new InspectionCandidate
            {
                Path = path,
                Uri = uri,
                OpenText = document.Text,
                Size = document.Text.Length
            });
        }
    }

    private void CollectDiskFiles(
        string rootPath,
        List<InspectionCandidate> candidates,
        HashSet<string> seenPaths,
        ProjectInspectionResponse response)
    {
        var stack = new Stack<string>();
        stack.Push(rootPath);
        while (stack.Count > 0)
        {
            var directory = stack.Pop();
            IEnumerable<string> subDirectories;
            IEnumerable<string> files;
            try
            {
                subDirectories = [.. Directory.EnumerateDirectories(directory).OrderBy(path => path, StringComparer.Ordinal)];
                files = [.. Directory.EnumerateFiles(directory, "*.old8").OrderBy(path => path, StringComparer.Ordinal)];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                response.Failed++;
                response.FailedFiles.Add(new ProjectInspectionSkippedFile
                {
                    Uri = SafeUri(directory),
                    Reason = ex.GetType().Name
                });
                continue;
            }

            foreach (var file in files)
            {
                var fullPath = Path.GetFullPath(file);
                if (!seenPaths.Add(fullPath))
                {
                    continue;
                }

                long size = 0;
                try
                {
                    size = new FileInfo(fullPath).Length;
                }
                catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                    // 读取阶段会报告具体错误
                }

                candidates.Add(new InspectionCandidate
                {
                    Path = fullPath,
                    Uri = SafeUri(fullPath),
                    Size = size
                });
            }

            foreach (var child in subDirectories.Reverse())
            {
                var name = Path.GetFileName(child);
                if (IgnoredDirectories.Contains(name))
                {
                    continue;
                }

                if (string.Equals(name, "packages", StringComparison.OrdinalIgnoreCase))
                {
                    response.Skipped++;
                    response.SkippedFiles.Add(new ProjectInspectionSkippedFile
                    {
                        Uri = SafeUri(child),
                        Reason = "package-directory"
                    });
                    continue;
                }

                try
                {
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }
                }
                catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                    continue;
                }

                stack.Push(child);
            }
        }
    }

    private static bool TryGetPath(string uri, out string path)
    {
        path = "";
        try
        {
            if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) || !parsed.IsFile)
            {
                return false;
            }

            var resolved = DocumentUri.From(uri).GetFileSystemPath();
            if (string.IsNullOrWhiteSpace(resolved))
            {
                return false;
            }

            path = Path.GetFullPath(resolved);
            return true;
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return false;
        }
    }

    private static string SafeUri(string path)
    {
        try
        {
            return DocumentUri.FromFileSystemPath(path).ToString();
        }
        catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
            return path;
        }
    }

    private sealed class InspectionCandidate
    {
        public required string Path { get; init; }
        public required string Uri { get; init; }
        public string? OpenText { get; init; }
        public long Size { get; init; }
    }
}
