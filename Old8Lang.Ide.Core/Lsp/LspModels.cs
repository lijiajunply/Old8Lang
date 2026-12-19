using System.Text.Json;
using System.Text.Json.Serialization;

namespace Old8Lang.Ide.Core.Lsp;

public sealed record LspPosition(
    [property: JsonPropertyName("line")] int Line,
    [property: JsonPropertyName("character")] int Character);

public sealed record LspRange(
    [property: JsonPropertyName("start")] LspPosition Start,
    [property: JsonPropertyName("end")] LspPosition End);

public sealed record LspLocation(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("range")] LspRange Range);

public sealed record LspDiagnostic(
    [property: JsonPropertyName("range")] LspRange Range,
    [property: JsonPropertyName("severity")] int? Severity,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("source")] string? Source = null,
    [property: JsonPropertyName("code")] JsonElement? Code = null);

public sealed record LspPublishDiagnosticsParams(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("version")] int? Version,
    [property: JsonPropertyName("diagnostics")] IReadOnlyList<LspDiagnostic> Diagnostics);

public sealed record LspCompletionItem(
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("kind")] int? Kind = null,
    [property: JsonPropertyName("detail")] string? Detail = null,
    [property: JsonPropertyName("documentation")] JsonElement? Documentation = null,
    [property: JsonPropertyName("insertText")] string? InsertText = null,
    [property: JsonPropertyName("insertTextFormat")] int? InsertTextFormat = null,
    [property: JsonPropertyName("textEdit")] LspTextEdit? TextEdit = null,
    [property: JsonPropertyName("additionalTextEdits")] IReadOnlyList<LspTextEdit>? AdditionalTextEdits = null,
    [property: JsonPropertyName("sortText")] string? SortText = null,
    [property: JsonPropertyName("filterText")] string? FilterText = null,
    [property: JsonPropertyName("labelDetails")] JsonElement? LabelDetails = null);

public sealed record LspCompletionList(
    IReadOnlyList<LspCompletionItem> Items,
    bool IsIncomplete);

public sealed record LspHoverResult(
    string MarkdownContent,
    LspRange? Range = null);

public sealed record LspSignatureHelpResult(
    string ActiveSignatureLabel,
    string? Documentation,
    int ActiveSignature,
    int ActiveParameter,
    IReadOnlyList<string> Parameters);

public sealed record LspTextEdit(
    [property: JsonPropertyName("range")] LspRange Range,
    [property: JsonPropertyName("newText")] string? NewText);

public sealed record LspTextDocumentEdit(
    string Uri,
    int? Version,
    IReadOnlyList<LspTextEdit> Edits);

public sealed record LspWorkspaceEdit(
    IReadOnlyDictionary<string, IReadOnlyList<LspTextEdit>> Changes,
    IReadOnlyList<LspTextDocumentEdit>? DocumentChanges = null)
{
    /// <summary>优先使用带版本的 documentChanges，缺失时兼容旧协议的 changes。</summary>
    public IReadOnlyList<LspTextDocumentEdit> EffectiveDocumentChanges =>
        DocumentChanges is { Count: > 0 }
            ? DocumentChanges
            : Changes.Select(pair => new LspTextDocumentEdit(pair.Key, null, pair.Value)).ToList();

    public int AffectedFileCount =>
        DocumentChanges is { Count: > 0 } ? DocumentChanges.Count : Changes.Count;
}

public sealed record LspDocumentSymbol(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("detail")] string? Detail,
    [property: JsonPropertyName("kind")] int Kind,
    [property: JsonPropertyName("range")] LspRange Range,
    [property: JsonPropertyName("selectionRange")] LspRange SelectionRange,
    [property: JsonPropertyName("children")] IReadOnlyList<LspDocumentSymbol>? Children = null);

public sealed record LspWorkspaceSymbol(
    string Name,
    int Kind,
    string? ContainerName,
    LspLocation Location);

public sealed record LspCodeAction(
    string Title,
    string? Kind,
    LspWorkspaceEdit? Edit,
    string? DisabledReason = null,
    bool IsPreferred = false)
{
    public bool IsDisabled => !string.IsNullOrWhiteSpace(DisabledReason);

    public bool IsExecutable => !IsDisabled && Edit is not null;
}

public sealed record LspFoldingRange(
    [property: JsonPropertyName("startLine")] int StartLine,
    [property: JsonPropertyName("endLine")] int EndLine,
    [property: JsonPropertyName("kind")] string? Kind = null);

public sealed record LspDocumentHighlight(
    [property: JsonPropertyName("range")] LspRange Range,
    [property: JsonPropertyName("kind")] int? Kind = null);

public sealed record LspDocumentLink(
    [property: JsonPropertyName("range")] LspRange Range,
    [property: JsonPropertyName("target")] string? Target = null,
    [property: JsonPropertyName("tooltip")] string? Tooltip = null);

public sealed record LspCodeLens(
    [property: JsonPropertyName("range")] LspRange Range,
    string? Title,
    string? CommandName = null,
    JsonElement? Arguments = null);

public sealed record LspInlayHint(
    LspPosition Position,
    string Label,
    int? Kind = null);

public sealed record LspSemanticToken(
    int Line,
    int Character,
    int Length,
    int TokenType,
    int Modifiers)
{
    public string? TypeName { get; init; }
    public string[] ModifierNames { get; init; } = [];
}

public sealed record LspInlineValue(
    LspRange Range,
    string Text,
    bool IsRuntimeValue = false);


public sealed record WorkspaceIndexStatusDto(
    [property: JsonPropertyName("roots")] IReadOnlyList<string> Roots,
    [property: JsonPropertyName("fileBudget")] int FileBudget,
    [property: JsonPropertyName("diskFileCount")] int DiskFileCount,
    [property: JsonPropertyName("openDocumentCount")] int OpenDocumentCount,
    [property: JsonPropertyName("indexedFileCount")] int IndexedFileCount,
    [property: JsonPropertyName("brokenFileCount")] int BrokenFileCount,
    [property: JsonPropertyName("isTruncated")] bool IsTruncated,
    [property: JsonPropertyName("hasScanErrors")] bool HasScanErrors,
    [property: JsonPropertyName("isComplete")] bool IsComplete,
    [property: JsonPropertyName("lastScanUtc")] DateTime LastScanUtc,
    [property: JsonPropertyName("installedPackageCount")] int InstalledPackageCount = 0);


public sealed record LspDiscoveredTestCase(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("suite")] string Suite,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("line")] int Line,
    [property: JsonPropertyName("column")] int Column,
    [property: JsonPropertyName("endLine")] int EndLine,
    [property: JsonPropertyName("endColumn")] int EndColumn,
    [property: JsonPropertyName("suiteLine")] int SuiteLine,
    [property: JsonPropertyName("suiteColumn")] int SuiteColumn);

public sealed record LspTestDiscoveryResponse(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("projectRoot")] string? ProjectRoot,
    [property: JsonPropertyName("cases")] IReadOnlyList<LspDiscoveredTestCase> Cases);

public sealed record LspHierarchyItem(
    string Name,
    int Kind,
    string Uri,
    LspRange Range,
    LspRange SelectionRange,
    JsonElement RawItem,
    string? Detail = null);

public sealed record LspCallHierarchyEdge(
    LspHierarchyItem Item,
    IReadOnlyList<LspRange> FromRanges);

public sealed record LspProjectInspectionRequest(
    string RootUri,
    string? RunId = null,
    int FileBudget = 2000,
    int ChunkSize = 100);

public sealed record LspProjectInspectionDiagnostic(
    [property: JsonPropertyName("range")] LspRange Range,
    [property: JsonPropertyName("severity")] int Severity,
    [property: JsonPropertyName("code")] string? Code,
    [property: JsonPropertyName("source")] string? Source,
    [property: JsonPropertyName("message")] string Message);

public sealed record LspProjectInspectionFileIssues(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("fromOpenBuffer")] bool FromOpenBuffer,
    [property: JsonPropertyName("diagnostics")] IReadOnlyList<LspProjectInspectionDiagnostic> Diagnostics);

public sealed record LspProjectInspectionSkippedFile(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("reason")] string Reason);

public sealed record LspProjectInspectionResult(
    [property: JsonPropertyName("rootUri")] string RootUri,
    [property: JsonPropertyName("runId")] string? RunId,
    [property: JsonPropertyName("snapshotId")] string SnapshotId,
    [property: JsonPropertyName("configRevision")] int ConfigRevision,
    [property: JsonPropertyName("mode")] string? Mode,
    [property: JsonPropertyName("fileBudget")] int FileBudget,
    [property: JsonPropertyName("scanned")] int Scanned,
    [property: JsonPropertyName("analyzed")] int Analyzed,
    [property: JsonPropertyName("skipped")] int Skipped,
    [property: JsonPropertyName("failed")] int Failed,
    [property: JsonPropertyName("pending")] int Pending,
    [property: JsonPropertyName("total")] int Total,
    [property: JsonPropertyName("isPartial")] bool IsPartial,
    [property: JsonPropertyName("isCancelled")] bool IsCancelled,
    [property: JsonPropertyName("issues")] IReadOnlyList<LspProjectInspectionFileIssues> Issues,
    [property: JsonPropertyName("skippedFiles")] IReadOnlyList<LspProjectInspectionSkippedFile> SkippedFiles,
    [property: JsonPropertyName("failedFiles")] IReadOnlyList<LspProjectInspectionSkippedFile> FailedFiles);

public sealed record LspProjectInspectionProgress(
    [property: JsonPropertyName("runId")] string? RunId,
    [property: JsonPropertyName("snapshotId")] string SnapshotId,
    [property: JsonPropertyName("processed")] int Processed,
    [property: JsonPropertyName("total")] int Total,
    [property: JsonPropertyName("analyzed")] int Analyzed,
    [property: JsonPropertyName("issues")] int Issues,
    [property: JsonPropertyName("isComplete")] bool IsComplete);

public sealed record LspChangeSignatureTarget(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("kind")] string? Kind,
    [property: JsonPropertyName("range")] LspRange? Range,
    [property: JsonPropertyName("parameters")] IReadOnlyList<string>? Parameters,
    [property: JsonPropertyName("isPublic")] bool IsPublic,
    [property: JsonPropertyName("isMethod")] bool IsMethod,
    [property: JsonPropertyName("isTopLevel")] bool IsTopLevel,
    [property: JsonPropertyName("isSpeculative")] bool IsSpeculative);

public sealed record LspChangeSignatureImpactItem(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("range")] LspRange? Range,
    [property: JsonPropertyName("kind")] string? Kind,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("snippet")] string? Snippet,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("callTarget")] string? CallTarget);

public sealed record LspChangeSignatureImpactCounts(
    [property: JsonPropertyName("declarations")] int Declarations,
    [property: JsonPropertyName("directCalls")] int DirectCalls,
    [property: JsonPropertyName("uncertainCandidates")] int UncertainCandidates,
    [property: JsonPropertyName("unwritableTargets")] int UnwritableTargets,
    [property: JsonPropertyName("total")] int Total);

public sealed record LspChangeSignaturePreviewEdit(
    [property: JsonPropertyName("range")] LspRange Range,
    [property: JsonPropertyName("newText")] string NewText);

public sealed record LspChangeSignatureFileImpact(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("documentVersion")] int? DocumentVersion,
    [property: JsonPropertyName("isOpen")] bool IsOpen,
    [property: JsonPropertyName("declarations")] IReadOnlyList<LspChangeSignatureImpactItem>? Declarations,
    [property: JsonPropertyName("directCalls")] IReadOnlyList<LspChangeSignatureImpactItem>? DirectCalls,
    [property: JsonPropertyName("uncertainCandidates")] IReadOnlyList<LspChangeSignatureImpactItem>? UncertainCandidates,
    [property: JsonPropertyName("unwritableTargets")] IReadOnlyList<LspChangeSignatureImpactItem>? UnwritableTargets,
    [property: JsonPropertyName("edits")] IReadOnlyList<LspChangeSignaturePreviewEdit>? Edits,
    [property: JsonPropertyName("diff")] string? Diff);

public sealed record LspChangeSignaturePreview(
    [property: JsonPropertyName("parameter")] string? Parameter,
    [property: JsonPropertyName("newName")] string? NewName,
    [property: JsonPropertyName("isAllowed")] bool IsAllowed,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("files")] IReadOnlyList<LspChangeSignatureFileImpact>? Files);

public sealed record LspChangeSignatureImpactResult(
    [property: JsonPropertyName("target")] LspChangeSignatureTarget? Target,
    [property: JsonPropertyName("declarations")] IReadOnlyList<LspChangeSignatureImpactItem>? Declarations,
    [property: JsonPropertyName("directCalls")] IReadOnlyList<LspChangeSignatureImpactItem>? DirectCalls,
    [property: JsonPropertyName("uncertainCandidates")] IReadOnlyList<LspChangeSignatureImpactItem>? UncertainCandidates,
    [property: JsonPropertyName("unwritableTargets")] IReadOnlyList<LspChangeSignatureImpactItem>? UnwritableTargets,
    [property: JsonPropertyName("counts")] LspChangeSignatureImpactCounts? Counts,
    [property: JsonPropertyName("canApply")] bool CanApply,
    [property: JsonPropertyName("blockedReason")] string? BlockedReason,
    [property: JsonPropertyName("applyDisabledReason")] string? ApplyDisabledReason,
    [property: JsonPropertyName("isIndexComplete")] bool IsIndexComplete,
    [property: JsonPropertyName("indexIncompleteReason")] string? IndexIncompleteReason,
    [property: JsonPropertyName("parameter")] string? Parameter,
    [property: JsonPropertyName("preview")] LspChangeSignaturePreview? Preview,
    [property: JsonPropertyName("files")] IReadOnlyList<LspChangeSignatureFileImpact>? Files);
