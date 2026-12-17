namespace Old8Lang.Semantic;

public enum SemanticTargetMode
{
    Interpreter,
    Il,
    Vm
}

public enum SemanticModelReadiness
{
    Ready,
    Partial,
    Blocked
}

public enum SemanticBindingSource
{
    None,
    Local,
    TopLevel,
    ImportedExport,
    ImportAlias,
    ModuleAlias,
    ModuleAliasMember,
    Member,
    Speculative,
    BuiltIn
}

public enum TypeEvidenceKind
{
    ExplicitAnnotation,
    Inferred,
    Declaration,
    Unknown
}

public enum SemanticNullability
{
    Unknown,
    NonNull,
    Nullable
}

public enum SemanticUnknownReason
{
    None,
    ParseFailed,
    ProjectManifestInvalid,
    ProjectSnapshotIncomplete,
    WorkspaceIndexIncomplete,
    ModeNotConfigured,
    NoBinding,
    AmbiguousBinding,
    SpeculativeBinding,
    NonCallableTarget,
    MissingTypeAnnotation,
    DynamicType,
    TypeInferenceDisabled,
    TargetTypeUnknown
}

public enum SemanticCandidateStatus
{
    Selected,
    Ambiguous,
    Rejected
}
