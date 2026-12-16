using MediatR;
using Newtonsoft.Json;
using OmniSharp.Extensions.JsonRpc;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharpTextEdit = OmniSharp.Extensions.LanguageServer.Protocol.Models.TextEdit;
using OmniSharpRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;
using OmniSharpPosition = OmniSharp.Extensions.LanguageServer.Protocol.Models.Position;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary><c>old8lang/changeSignatureImpact</c> 请求：只读列出声明、直接调用、未知候选与不可写目标；提供 newName 时附带受限参数改名预览。</summary>
public sealed class ChangeSignatureImpactRequest : IRequest<ChangeSignatureImpactResponse>
{
    [JsonProperty("textDocument")]
    public ChangeSignatureTextDocument? TextDocument { get; set; }

    [JsonProperty("uri")]
    public string? Uri { get; set; }

    [JsonProperty("position")]
    public ChangeSignaturePositionRequest? Position { get; set; }

    [JsonProperty("line")]
    public int? Line { get; set; }

    [JsonProperty("character")]
    public int? Character { get; set; }

    [JsonProperty("column")]
    public int? Column { get; set; }

    /// <summary>可选：要映射的参数名；省略时优先取光标处参数或函数第一个参数。</summary>
    [JsonProperty("parameterName")]
    public string? ParameterName { get; set; }

    [JsonProperty("parameter")]
    public string? Parameter
    {
        set
        {
            if (ParameterName == null)
            {
                ParameterName = value;
            }
        }
    }

    /// <summary>可选：受限参数改名预览的新名称；提供时同时返回只读预览与是否可应用。</summary>
    [JsonProperty("newName")]
    public string? NewName { get; set; }
}

public sealed class ChangeSignatureTextDocument
{
    [JsonProperty("uri")]
    public string Uri { get; set; } = "";
}

public sealed class ChangeSignaturePositionRequest
{
    [JsonProperty("line")]
    public int Line { get; set; }

    [JsonProperty("character")]
    public int? Character { get; set; }

    [JsonProperty("column")]
    public int? Column { get; set; }
}

public sealed class ChangeSignaturePosition
{
    [JsonProperty("line")]
    public int Line { get; set; }

    [JsonProperty("character")]
    public int Character { get; set; }
}

public sealed class ChangeSignatureRange
{
    [JsonProperty("start")]
    public ChangeSignaturePosition Start { get; set; } = new();

    [JsonProperty("end")]
    public ChangeSignaturePosition End { get; set; } = new();
}

public sealed class ChangeSignatureTarget
{
    [JsonProperty("uri")]
    public string Uri { get; set; } = "";

    [JsonProperty("name")]
    public string Name { get; set; } = "";

    [JsonProperty("kind")]
    public string Kind { get; set; } = "";

    [JsonProperty("range")]
    public ChangeSignatureRange Range { get; set; } = new();

    [JsonProperty("parameters")]
    public List<string> Parameters { get; set; } = [];

    [JsonProperty("isPublic")]
    public bool IsPublic { get; set; }

    [JsonProperty("isMethod")]
    public bool IsMethod { get; set; }

    [JsonProperty("isTopLevel")]
    public bool IsTopLevel { get; set; }

    [JsonProperty("isSpeculative")]
    public bool IsSpeculative { get; set; }
}

public sealed class ChangeSignatureImpactItem
{
    [JsonProperty("uri")]
    public string Uri { get; set; } = "";

    [JsonProperty("range")]
    public ChangeSignatureRange Range { get; set; } = new();

    [JsonProperty("kind")]
    public string Kind { get; set; } = "";

    [JsonProperty("reason")]
    public string? Reason { get; set; }

    [JsonProperty("snippet")]
    public string? Snippet { get; set; }

    [JsonProperty("name")]
    public string? Name { get; set; }

    [JsonProperty("callTarget")]
    public string? CallTarget { get; set; }
}

public sealed class ChangeSignatureImpactCounts
{
    [JsonProperty("declarations")]
    public int Declarations { get; set; }

    [JsonProperty("directCalls")]
    public int DirectCalls { get; set; }

    [JsonProperty("uncertainCandidates")]
    public int UncertainCandidates { get; set; }

    [JsonProperty("unwritableTargets")]
    public int UnwritableTargets { get; set; }

    [JsonProperty("total")]
    public int Total { get; set; }
}

public sealed class ChangeSignaturePreviewEdit
{
    [JsonProperty("range")]
    public ChangeSignatureRange Range { get; set; } = new();

    [JsonProperty("newText")]
    public string NewText { get; set; } = "";
}

public sealed class ChangeSignatureFileImpact
{
    [JsonProperty("uri")]
    public string Uri { get; set; } = "";

    [JsonProperty("documentVersion")]
    public int? DocumentVersion { get; set; }

    [JsonProperty("isOpen")]
    public bool IsOpen { get; set; }

    [JsonProperty("declarations")]
    public List<ChangeSignatureImpactItem> Declarations { get; set; } = [];

    [JsonProperty("directCalls")]
    public List<ChangeSignatureImpactItem> DirectCalls { get; set; } = [];

    [JsonProperty("uncertainCandidates")]
    public List<ChangeSignatureImpactItem> UncertainCandidates { get; set; } = [];

    [JsonProperty("unwritableTargets")]
    public List<ChangeSignatureImpactItem> UnwritableTargets { get; set; } = [];

    [JsonProperty("edits")]
    public List<ChangeSignaturePreviewEdit> Edits { get; set; } = [];

    [JsonProperty("diff")]
    public string? Diff { get; set; }
}

public sealed class ChangeSignaturePreview
{
    [JsonProperty("parameter")]
    public string? Parameter { get; set; }

    [JsonProperty("newName")]
    public string? NewName { get; set; }

    [JsonProperty("isAllowed")]
    public bool IsAllowed { get; set; }

    [JsonProperty("reason")]
    public string? Reason { get; set; }

    [JsonProperty("files")]
    public List<ChangeSignatureFileImpact> Files { get; set; } = [];
}

public sealed class ChangeSignatureImpactResponse
{
    [JsonProperty("target")]
    public ChangeSignatureTarget? Target { get; set; }

    [JsonProperty("declarations")]
    public List<ChangeSignatureImpactItem> Declarations { get; set; } = [];

    [JsonProperty("directCalls")]
    public List<ChangeSignatureImpactItem> DirectCalls { get; set; } = [];

    [JsonProperty("uncertainCandidates")]
    public List<ChangeSignatureImpactItem> UncertainCandidates { get; set; } = [];

    [JsonProperty("unwritableTargets")]
    public List<ChangeSignatureImpactItem> UnwritableTargets { get; set; } = [];

    [JsonProperty("counts")]
    public ChangeSignatureImpactCounts Counts { get; set; } = new();

    [JsonProperty("canApply")]
    public bool CanApply { get; set; }

    [JsonProperty("blockedReason")]
    public string? BlockedReason { get; set; }

    [JsonProperty("applyDisabledReason")]
    public string? ApplyDisabledReason { get; set; }

    [JsonProperty("isIndexComplete")]
    public bool IsIndexComplete { get; set; } = true;

    [JsonProperty("indexIncompleteReason")]
    public string? IndexIncompleteReason { get; set; }

    [JsonProperty("parameter")]
    public string? Parameter { get; set; }

    [JsonProperty("preview")]
    public ChangeSignaturePreview? Preview { get; set; }

    [JsonProperty("files")]
    public List<ChangeSignatureFileImpact> Files { get; set; } = [];
}

[Method("old8lang/changeSignatureImpact")]
public interface IChangeSignatureImpactHandler
    : IJsonRpcRequestHandler<ChangeSignatureImpactRequest, ChangeSignatureImpactResponse>
{
}

/// <summary>
/// 更改签名只读影响分析处理器。不写入磁盘、不修改文档版本或工作区快照；
/// 预览只基于当前快照计算拟编辑内容与逐文件差异。
/// </summary>
public sealed class ChangeSignatureImpactHandler(
    DocumentManager documentManager,
    WorkspaceIndex? workspaceIndex = null) : IChangeSignatureImpactHandler
{
    public Task<ChangeSignatureImpactResponse> Handle(
        ChangeSignatureImpactRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var effectiveWorkspace = workspaceIndex ?? documentManager.WorkspaceIndex;
        var uri = request.TextDocument?.Uri;
        if (string.IsNullOrWhiteSpace(uri))
        {
            uri = request.Uri;
        }

        if (string.IsNullOrWhiteSpace(uri))
        {
            return Task.FromResult(BlockedResponse("请求缺少文档 URI。"));
        }

        var document = documentManager.GetDocument(uri);
        if (document?.Tokens == null || document.Tokens.Count == 0)
        {
            return Task.FromResult(BlockedResponse("文档未打开或缺少可分析的解析结果。"));
        }

        var line = request.Position?.Line ?? request.Line ?? 0;
        var character = request.Position?.Character
                        ?? request.Position?.Column
                        ?? request.Character
                        ?? request.Column
                        ?? 0;

        var result = ChangeSignatureAnalyzer.Analyze(
            document,
            Math.Max(0, line),
            Math.Max(0, character),
            effectiveWorkspace,
            request.ParameterName,
            request.NewName);

        var response = BuildResponse(result, document, effectiveWorkspace);
        return Task.FromResult(response);
    }

    private static ChangeSignatureImpactResponse BlockedResponse(string reason)
    {
        return new ChangeSignatureImpactResponse
        {
            CanApply = false,
            BlockedReason = reason,
            ApplyDisabledReason = reason,
            Counts = new ChangeSignatureImpactCounts()
        };
    }

    private ChangeSignatureImpactResponse BuildResponse(
        SignatureImpactResult result,
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex)
    {
        var analysis = result.Analysis;
        var declarations = analysis.Declarations.Select(ToItem).ToList();
        var directCalls = analysis.DirectCalls.Select(ToItem).ToList();
        var uncertain = analysis.UncertainCandidates.Select(ToItem).ToList();
        var unwritable = analysis.UnwritableTargets.Select(ToItem).ToList();

        var response = new ChangeSignatureImpactResponse
        {
            Target = analysis.Target == null
                ? null
                : new ChangeSignatureTarget
                {
                    Uri = analysis.Target.Location.Uri,
                    Name = analysis.Target.Name,
                    Kind = analysis.Target.Kind.ToString(),
                    Range = ToRange(analysis.Target.Location),
                    Parameters = analysis.Target.Parameters.Select(p => p.Name).ToList(),
                    IsPublic = analysis.IsExported,
                    IsMethod = analysis.Target.Kind == SymbolKind.Method,
                    IsTopLevel = analysis.Target.IsTopLevel,
                    IsSpeculative = analysis.TargetSpeculative
                },
            Declarations = declarations,
            DirectCalls = directCalls,
            UncertainCandidates = uncertain,
            UnwritableTargets = unwritable,
            Counts = new ChangeSignatureImpactCounts
            {
                Declarations = declarations.Count,
                DirectCalls = directCalls.Count,
                UncertainCandidates = uncertain.Count,
                UnwritableTargets = unwritable.Count,
                Total = declarations.Count + directCalls.Count + uncertain.Count + unwritable.Count
            },
            IsIndexComplete = analysis.IsIndexComplete,
            IndexIncompleteReason = analysis.IndexIncompleteReason,
            Parameter = result.Parameter?.Name
        };

        string? blockedReason;
        if (result.PreviewPlan != null)
        {
            response.CanApply = result.PreviewPlan.IsAllowed;
            blockedReason = result.PreviewPlan.Reason;
        }
        else
        {
            (response.CanApply, blockedReason) = EvaluateReadOnlyApply(analysis);
        }

        response.BlockedReason = blockedReason;
        response.ApplyDisabledReason = blockedReason;

        if (result.PreviewPlan != null)
        {
            var previewFiles = BuildPreviewFiles(
                result.PreviewPlan,
                document,
                workspaceIndex,
                result.PreviewPlan.Parameter?.Name ?? result.Parameter?.Name);
            response.Preview = new ChangeSignaturePreview
            {
                Parameter = result.PreviewPlan.Parameter?.Name ?? result.Parameter?.Name,
                NewName = result.PreviewPlan.NewName,
                IsAllowed = result.PreviewPlan.IsAllowed,
                Reason = result.PreviewPlan.Reason,
                Files = previewFiles
            };

            // 让顶层 files 同时携带分类项与预览编辑/差异，便于只读预览逐文件查看。
            response.Files = MergeFiles(
                BuildImpactFiles(analysis, document, workspaceIndex),
                previewFiles);
        }
        else
        {
            response.Files = BuildImpactFiles(analysis, document, workspaceIndex);
        }

        return response;
    }

    private static (bool CanApply, string? Reason) EvaluateReadOnlyApply(SignatureFunctionAnalysis analysis)
    {
        if (!analysis.TargetResolved || analysis.Target == null)
        {
            return (false, analysis.ResolutionFailure ?? "无法解析目标函数。");
        }

        if (analysis.TargetSpeculative)
        {
            return (false, "目标函数绑定为推测结果，无法证明调用点完整。");
        }

        if (!analysis.IsIndexComplete)
        {
            return (false, analysis.IndexIncompleteReason ?? "工作区索引不完整，无法证明调用点已穷举。");
        }

        if (analysis.UncertainCandidates.Count > 0)
        {
            return (false, $"仍有 {analysis.UncertainCandidates.Count} 个调用无法确认");
        }

        if (analysis.UnwritableTargets.Count > 0)
        {
            return (false, analysis.UnwritableTargets[0].Reason ?? "目标不在可写子集内。");
        }

        if (!analysis.HasFunctionScope)
        {
            return (false, "目标缺少完整的函数作用域信息。");
        }

        return (true, null);
    }

    private List<ChangeSignatureFileImpact> BuildImpactFiles(
        SignatureFunctionAnalysis analysis,
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex)
    {
        var all = analysis.Declarations
            .Concat(analysis.DirectCalls)
            .Concat(analysis.UncertainCandidates)
            .Concat(analysis.UnwritableTargets)
            .ToList();
        var files = new List<ChangeSignatureFileImpact>();

        foreach (var group in all.GroupBy(item => item.Uri, StringComparer.Ordinal))
        {
            var file = new ChangeSignatureFileImpact
            {
                Uri = group.Key,
                DocumentVersion = GetDocumentVersion(group.Key, document, workspaceIndex),
                IsOpen = IsOpenFile(group.Key, document, workspaceIndex)
            };

            foreach (var entry in group)
            {
                var item = ToItem(entry);
                switch (entry.Kind)
                {
                    case "declaration":
                        file.Declarations.Add(item);
                        break;
                    case "directCall":
                        file.DirectCalls.Add(item);
                        break;
                    case "uncertain":
                        file.UncertainCandidates.Add(item);
                        break;
                    case "unwritable":
                        file.UnwritableTargets.Add(item);
                        break;
                }
            }

            files.Add(file);
        }

        return files;
    }

    private List<ChangeSignatureFileImpact> BuildPreviewFiles(
        ParameterRenamePlan plan,
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex,
        string? parameterName)
    {
        var files = new List<ChangeSignatureFileImpact>();
        if (!plan.IsAllowed || plan.Locations.Count == 0)
        {
            return files;
        }

        foreach (var group in plan.Locations.GroupBy(location => location.Uri, StringComparer.Ordinal))
        {
            var fileUri = group.Key;
            var edits = group
                .OrderBy(location => location.Line)
                .ThenBy(location => location.Column)
                .Select(location => new ChangeSignaturePreviewEdit
                {
                    Range = ToRange(location),
                    NewText = plan.NewName ?? ""
                })
                .ToList();

            string? diff = null;
            var fileText = GetText(fileUri, document, workspaceIndex);
            if (fileText != null)
            {
                var lspEdits = edits.Select(edit => new OmniSharpTextEdit
                {
                    Range = ToOmniSharpRange(edit.Range),
                    NewText = edit.NewText
                }).ToList();
                var updated = SafeEditText.ApplyEdits(fileText, lspEdits);
                diff = BuildFileDiff(fileUri, fileText, updated);
            }

            files.Add(new ChangeSignatureFileImpact
            {
                Uri = fileUri,
                DocumentVersion = GetDocumentVersion(fileUri, document, workspaceIndex),
                IsOpen = IsOpenFile(fileUri, document, workspaceIndex),
                Edits = edits,
                Diff = diff,
                DirectCalls = [],
                Declarations = [],
                UncertainCandidates = [],
                UnwritableTargets = []
            });
        }

        _ = parameterName;
        return files;
    }

    private static List<ChangeSignatureFileImpact> MergeFiles(
        List<ChangeSignatureFileImpact> impactFiles,
        List<ChangeSignatureFileImpact> previewFiles)
    {
        var merged = impactFiles.ToDictionary(file => file.Uri, StringComparer.Ordinal);
        foreach (var preview in previewFiles)
        {
            if (merged.TryGetValue(preview.Uri, out var existing))
            {
                existing.Edits = preview.Edits;
                existing.Diff = preview.Diff;
            }
            else
            {
                merged[preview.Uri] = preview;
            }
        }

        return merged.Values
            .OrderBy(file => file.Uri, StringComparer.Ordinal)
            .ToList();
    }

    private static ChangeSignatureImpactItem ToItem(SignatureLocation entry)
    {
        return new ChangeSignatureImpactItem
        {
            Uri = entry.Uri,
            Range = ToRange(entry.Location),
            Kind = entry.Kind,
            Reason = entry.Reason,
            Snippet = entry.Snippet,
            Name = entry.Name,
            CallTarget = entry.CallTarget
        };
    }

    private static ChangeSignatureRange ToRange(SourceLocation location)
    {
        return new ChangeSignatureRange
        {
            Start = new ChangeSignaturePosition
            {
                Line = Math.Max(0, location.Line),
                Character = Math.Max(0, location.Column)
            },
            End = new ChangeSignaturePosition
            {
                Line = Math.Max(0, location.EndLine),
                Character = Math.Max(0, location.EndColumn)
            }
        };
    }

    private static OmniSharpRange ToOmniSharpRange(ChangeSignatureRange range)
    {
        return new OmniSharpRange(
            new OmniSharpPosition(range.Start.Line, range.Start.Character),
            new OmniSharpPosition(range.End.Line, range.End.Character));
    }

    private static string? GetText(string uri, DocumentParseResult document, WorkspaceIndex? workspaceIndex)
    {
        if (string.Equals(uri, document.Uri, StringComparison.Ordinal))
        {
            return document.Text;
        }

        return workspaceIndex?.GetFiles()
            .FirstOrDefault(file => string.Equals(file.Uri, uri, StringComparison.Ordinal))
            ?.Text;
    }

    private int? GetDocumentVersion(string uri, DocumentParseResult document, WorkspaceIndex? workspaceIndex)
    {
        if (string.Equals(uri, document.Uri, StringComparison.Ordinal))
        {
            return document.DocumentVersion;
        }

        var indexed = workspaceIndex?.GetFiles()
            .FirstOrDefault(file => string.Equals(file.Uri, uri, StringComparison.Ordinal));
        if (indexed != null)
        {
            return indexed.DocumentVersion ?? documentManager.GetLatestDocumentVersion(uri);
        }

        return documentManager.GetLatestDocumentVersion(uri);
    }

    private static bool IsOpenFile(string uri, DocumentParseResult document, WorkspaceIndex? workspaceIndex)
    {
        if (string.Equals(uri, document.Uri, StringComparison.Ordinal))
        {
            return true;
        }

        return workspaceIndex?.GetFiles()
            .Any(file => string.Equals(file.Uri, uri, StringComparison.Ordinal) && file.IsOpen) ?? false;
    }

    private static string BuildFileDiff(string uri, string before, string after)
    {
        var beforeLines = SafeEditText.SplitLinesWithoutCr(before);
        var afterLines = SafeEditText.SplitLinesWithoutCr(after);
        var builder = new System.Text.StringBuilder();
        builder.Append("--- ").Append(uri).Append('\n');
        builder.Append("+++ ").Append(uri).Append('\n');

        var max = Math.Max(beforeLines.Length, afterLines.Length);
        for (var i = 0; i < max; i++)
        {
            var oldLine = i < beforeLines.Length ? beforeLines[i] : null;
            var newLine = i < afterLines.Length ? afterLines[i] : null;
            if (string.Equals(oldLine, newLine, StringComparison.Ordinal))
            {
                continue;
            }

            builder.Append("@@ -").Append(i + 1).Append(" +").Append(i + 1).Append(" @@\n");
            if (oldLine != null)
            {
                builder.Append('-').Append(oldLine).Append('\n');
            }

            if (newLine != null)
            {
                builder.Append('+').Append(newLine).Append('\n');
            }
        }

        return builder.ToString();
    }
}
