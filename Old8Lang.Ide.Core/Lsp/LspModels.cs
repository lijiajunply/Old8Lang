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
    [property: JsonPropertyName("additionalTextEdits")] IReadOnlyList<LspTextEdit>? AdditionalTextEdits = null);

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
    LspWorkspaceEdit? Edit);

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
    string? Title);

public sealed record LspInlayHint(
    LspPosition Position,
    string Label,
    int? Kind = null);

public sealed record LspInlineValue(
    LspRange Range,
    string Text);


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
    JsonElement RawItem);
