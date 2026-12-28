namespace Old8Lang.Semantic;

public sealed record SemanticSourceSpan(string Uri, int Line, int Column, int EndLine, int EndColumn)
{
    public static SemanticSourceSpan At(string uri, int line, int column, int length)
    {
        return new SemanticSourceSpan(uri, line, column, line, column + Math.Max(0, length));
    }
}

public sealed record SemanticIssue(
    SemanticUnknownReason Reason,
    string Message,
    string? DiagnosticCode = null);

public sealed record SemanticTypeEvidence(
    string? TypeName,
    TypeEvidenceKind Kind,
    SemanticNullability Nullability,
    string Reason,
    SemanticUnknownReason UnknownReason,
    SemanticSourceSpan? DeclaredAt)
{
    public bool IsKnown => Kind != TypeEvidenceKind.Unknown && !string.IsNullOrWhiteSpace(TypeName);

    public static SemanticTypeEvidence Unknown(
        SemanticUnknownReason reason,
        string message,
        SemanticSourceSpan? declaredAt = null)
    {
        return new SemanticTypeEvidence(
            null,
            TypeEvidenceKind.Unknown,
            SemanticNullability.Unknown,
            message,
            reason,
            declaredAt);
    }
}

public sealed record SemanticCallCandidate(
    string Name,
    string? Identity,
    SemanticSourceSpan? Definition,
    string Kind,
    string? ReturnType,
    int ParameterCount,
    int RequiredParameterCount,
    bool IsMember,
    SemanticCandidateStatus Status,
    SemanticUnknownReason UnknownReason,
    string Reason,
    IReadOnlyList<int?> ArgumentToParameter);

public sealed record SemanticModeLimitation(
    SemanticTargetMode Mode,
    string Feature,
    bool IsSupported,
    string DiagnosticCode,
    string Reason,
    SemanticSourceSpan Location);

public sealed record SemanticOccurrence(
    SemanticSourceSpan Location,
    string Name,
    string? SymbolIdentity,
    string? ReferenceIdentity,
    SemanticBindingSource BindingSource,
    bool IsSpeculative,
    SemanticTypeEvidence TypeEvidence,
    IReadOnlyList<SemanticCallCandidate> Candidates,
    SemanticUnknownReason UnknownReason,
    string? UnknownMessage,
    string? DiagnosticCode,
    IReadOnlyList<SemanticSourceSpan> RelatedLocations)
{
    public bool HasBinding => !string.IsNullOrEmpty(SymbolIdentity);
}

public sealed record SemanticTypeInferenceSnapshot(
    bool Enabled,
    bool InferParameterTypesFromCalls,
    bool InferReturnTypesFromBody,
    bool FallbackToDynamic,
    double MinimumConfidence);

public sealed record SemanticProjectSnapshot(
    string ProjectKey,
    string? RootDirectory,
    string? ConfigPath,
    string? ProjectName,
    bool IsValidManifest,
    string? ManifestError,
    string DocumentUri,
    long InternalDocumentVersion,
    int? ClientDocumentVersion,
    int ConfigRevision,
    SemanticTargetMode? Mode,
    string ModeSource,
    string DependencyExportVersion,
    SemanticTypeInferenceSnapshot TypeInference,
    string CacheKey);

public sealed record SemanticAnalysisSnapshot(
    SemanticProjectSnapshot Project,
    SemanticModelReadiness Readiness,
    IReadOnlyList<SemanticIssue> ReadinessReasons,
    IReadOnlyList<SemanticOccurrence> Occurrences,
    IReadOnlyList<SemanticModeLimitation> ModeLimitations,
    IReadOnlyList<SemanticIssue> UnknownReasons)
{
    public bool IsReady => Readiness == SemanticModelReadiness.Ready;

    public SemanticOccurrence? FindOccurrence(string uri, int line, int column)
    {
        SemanticOccurrence? found = null;
        foreach (var occurrence in Occurrences)
        {
            if (occurrence.Location.Uri == uri &&
                occurrence.Location.Line == line &&
                occurrence.Location.Column == column)
            {
                if (found is not null && found.ReferenceIdentity != occurrence.ReferenceIdentity)
                    return null;
                if (found is null || occurrence.TypeEvidence.IsKnown)
                    found = occurrence;
            }
        }

        return found;
    }
}
