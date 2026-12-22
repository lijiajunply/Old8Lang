using MediatR;
using OmniSharp.Extensions.JsonRpc;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using LspRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.LanguageServer.Services;

public enum RefactorCertainty
{
    Proven,
    DynamicUncertain,
    Blocked
}

public sealed record RefactorEditItem(
    string EditId,
    LspRange Range,
    string OriginalText,
    string NewText,
    RefactorCertainty Certainty,
    bool DefaultSelected,
    string Category,
    string Explanation);

public sealed record RefactorFileChange(
    string Uri,
    string RelativePath,
    int? ExpectedVersion,
    IReadOnlyList<RefactorEditItem> Edits,
    string? NewUri = null,
    bool IsCreate = false,
    bool IsDelete = false);

public sealed record RefactorPlan(
    string PlanId,
    string Kind,
    string Title,
    bool IsWorkspaceIndexComplete,
    string? IndexIncompleteReason,
    IReadOnlyList<RefactorFileChange> FileChanges,
    IReadOnlyList<string> BlockingReasons);

public sealed record RefactorFileMoveEntry(string SourcePath, string TargetPath);

[Parallel]
[Method("old8lang/refactor/prepare", Direction.ClientToServer)]
public sealed record RefactorPrepareRequest(
    string Uri,
    int Line,
    int Character) : IRequest<RefactorPrepareResponse>;

public sealed record RefactorPrepareResponse(
    bool CanRefactor,
    IReadOnlyList<string> AvailableKinds,
    string? SymbolName,
    string? Reason);

[Parallel]
[Method("old8lang/refactor/planMoveFiles", Direction.ClientToServer)]
public sealed record RefactorPlanMoveFilesRequest(
    string WorkspaceRoot,
    IReadOnlyList<RefactorFileMoveEntry> Moves) : IRequest<RefactorPlan>;

[Parallel]
[Method("old8lang/refactor/plan", Direction.ClientToServer)]
public sealed record RefactorPlanRequest(
    string Kind,
    string Uri,
    int Line,
    int Character,
    string? TargetFilePath = null,
    string? NewName = null) : IRequest<RefactorPlan>;
