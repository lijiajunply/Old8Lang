namespace Old8Lang.Semantic;

public enum TypeCheckLevel
{
    Dynamic,
    Checked,
    Strict
}

public enum TypeCheckSourceKind
{
    Default,
    ProjectConfig,
    FileHeader,
    CliOverride
}

public enum StaticSemanticDiagnosticSeverity
{
    Error,
    Warning,
    Information,
    Hint
}

public static class StaticDiagnosticCodes
{
    public const string TypeMismatch = "O8-TYPE-001";
    public const string NullDereference = "O8-NULL-001";
    public const string NonExhaustive = "O8-EXH-001";
    public const string Unreachable = "O8-UNR-001";
    public const string ModeIncompatible = "O8-MODE-001";
    public const string UnknownEvidence = "O8-SEM-003";
    public const string Configuration = "O8-CONFIG-001";
    public const string AmbiguousCall = "O8-TYPE-002";
    public const string RecursiveInference = "O8-TYPE-003";
    public const string ContractPreconditionViolation = "O8-CONTRACT-001";
    public const string ContractPostconditionViolation = "O8-CONTRACT-002";
    public const string ContractDeclarationInvalid = "O8-CONTRACT-003";
    public const string ContractInvariantViolation = "O8-CONTRACT-004";
}

public static class StaticDiagnosticSource
{
    public const string Name = "Old8Lang Semantic";
    public const string ModeSourceName = "Old8Lang Mode";
    public const string ConfigSourceName = "Old8Lang Config";
}

public static class StaticQuickFixKinds
{
    public const string AddLambdaAnnotation = "add-lambda-annotation";
    public const string AddNullGuard = "add-null-guard";
    public const string UseSafeAccess = "use-safe-access";
    public const string AddMatchBranch = "add-match-branch";
    public const string AddRequiredField = "add-required-field";
    public const string MakeExplicitDynamic = "make-explicit-dynamic";
}

public sealed record TypeCheckSource(
    TypeCheckSourceKind Kind,
    string Description,
    string? Location = null,
    string? RawValue = null,
    bool IsValid = true)
{
    public static TypeCheckSource Default { get; } =
        new(TypeCheckSourceKind.Default, "默认 Dynamic", null, "dynamic");
}

public sealed record TypeCheckSelection(
    TypeCheckLevel Level,
    TypeCheckSource Source,
    IReadOnlyList<TypeCheckSource> ConsideredSources,
    IReadOnlyList<StaticSemanticDiagnostic> Diagnostics,
    string? CliOverrideRaw = null,
    bool CliOverrideInvalid = false)
{
    public static TypeCheckSelection DynamicDefault { get; } =
        new(TypeCheckLevel.Dynamic, TypeCheckSource.Default, [], []);

    public string LevelName => Level.ToString().ToLowerInvariant();
}

public sealed record StaticRelatedLocation(
    string Uri,
    int Line,
    int Column,
    int EndLine,
    int EndColumn,
    string Message);

public sealed record StaticTextEdit(
    string Uri,
    int StartLine,
    int StartColumn,
    int EndLine,
    int EndColumn,
    string NewText);

public sealed record StaticQuickFix(
    string Kind,
    string Title,
    IReadOnlyList<StaticTextEdit> Edits,
    string? Description = null,
    bool RequiresRecheck = true);

public sealed record StaticSemanticDiagnostic(
    string Code,
    StaticSemanticDiagnosticSeverity Severity,
    string Message,
    string Uri,
    int Line,
    int Column,
    int EndLine,
    int EndColumn,
    string Source,
    string? RuleCategory = null,
    IReadOnlyList<StaticRelatedLocation>? RelatedLocations = null,
    StaticQuickFix? Fix = null)
{
    public bool IsError => Severity == StaticSemanticDiagnosticSeverity.Error;
}

public sealed record StaticCallCandidateInfo(
    string Name,
    string? Identity,
    string? Kind,
    string? DefinitionUri,
    int DefinitionLine,
    int DefinitionColumn,
    string ReturnType,
    int ParameterCount,
    int RequiredParameterCount,
    bool Selected,
    string Status,
    string Reason,
    string? ParameterSignature = null);

public sealed record StaticSemanticEvidence(
    string Kind,
    string Name,
    string Uri,
    int Line,
    int Column,
    int EndLine,
    int EndColumn,
    string TypeName,
    SemanticNullability Nullability,
    TypeEvidenceKind EvidenceKind,
    SemanticUnknownReason UnknownReason,
    string Reason,
    string? SymbolIdentity = null,
    string? DeclarationIdentity = null,
    string? ScopeIdentity = null,
    IReadOnlyList<StaticCallCandidateInfo>? CandidateDetails = null)
{
    public bool IsKnown => EvidenceKind != TypeEvidenceKind.Unknown;
}

public sealed record StaticBranchCoverage(
    string Uri,
    int Line,
    int Column,
    string DomainKind,
    string TypeName,
    IReadOnlyList<string> DeclaredValues,
    IReadOnlyList<string> CoveredValues,
    IReadOnlyList<string> MissingValues,
    IReadOnlyList<string> UnreachableBranches,
    bool HasDefault,
    bool DomainClosed,
    bool IsExhaustive,
    bool CoverageProvable,
    string Reason);

public sealed record StaticNullabilityFact(
    string Uri,
    string Symbol,
    int Line,
    int Column,
    SemanticNullability Nullability,
    string State,
    string Reason,
    bool IsProof);

public sealed record StaticSemanticResult(
    string Uri,
    TypeCheckSelection TypeCheck,
    SemanticTargetMode Mode,
    IReadOnlyList<StaticSemanticDiagnostic> Diagnostics,
    IReadOnlyList<StaticSemanticEvidence> Evidence,
    IReadOnlyList<StaticCallCandidateInfo> Calls,
    IReadOnlyList<StaticBranchCoverage> BranchCoverage,
    IReadOnlyList<StaticNullabilityFact> NullabilityFacts,
    IReadOnlyList<string> AnalyzedModules,
    IReadOnlyList<string> ExternalModules,
    IReadOnlyList<string> AnalysisNotes,
    string CacheKey,
    string Fingerprint)
{
    public bool HasErrors => Diagnostics.Any(d => d.IsError);
    public SemanticAnalysisSnapshot? Snapshot { get; init; }

    /// <summary>
    /// 当前文件声明的函数结构事实。null 表示旧摘要缺少该字段，空列表表示已分析但没有函数声明。
    /// </summary>
    public IReadOnlyList<StaticFunctionAnalysisFact>? FunctionFacts { get; init; }
}

public sealed record StaticSemanticOptions
{
    public required string Uri { get; init; }
    public required string SourceText { get; init; }
    public required AST.Statement.BlockStatement Ast { get; init; }
    public string? FilePath { get; init; }
    public TypeCheckSelection TypeCheck { get; init; } = TypeCheckSelection.DynamicDefault;
    public SemanticTargetMode Mode { get; init; } = SemanticTargetMode.Interpreter;
    public bool TypeInferenceEnabled { get; init; } = true;
    public bool InferParameterTypesFromCalls { get; init; } = true;
    public bool InferReturnTypesFromBody { get; init; } = true;
    public bool FallbackToDynamic { get; init; } = true;
    public string? CliTypeCheckOverride { get; init; }
    public string? ProjectRoot { get; init; }
    public bool IncludeConfigurationDiagnostics { get; init; } = true;
    public bool ExplicitTargetRequested { get; init; }
    public Func<string, string?, StaticResolvedModule?>? ModuleProvider { get; init; }
    public StaticSemanticAnalysisCache? Cache { get; init; }
    public IReadOnlyList<FileHeaderDirectiveInfo>? HeaderDirectives { get; init; }
    public SemanticAnalysisSnapshot? Snapshot { get; init; }
}

public sealed record StaticResolvedModule(
    string Key,
    string Uri,
    string? FilePath,
    string SourceText,
    AST.Statement.BlockStatement Ast,
    IReadOnlyList<FileHeaderDirectiveInfo> HeaderDirectives,
    TypeCheckSelection TypeCheck);

/// <summary>
/// Snapshot-scoped memo used for incremental analyses. Entries are keyed by source text hash,
/// effective config, dependency export version and mode; callers still need the returned cache
/// key to decide whether a cached result is still valid for the current snapshot.
/// </summary>
public sealed class StaticSemanticAnalysisCache
{
    private readonly Dictionary<string, StaticModuleSummary> _modules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModuleInfoSnapshot> _moduleInfos = new(StringComparer.Ordinal);

    public bool TryGetModule(string key, out StaticModuleSummary? summary) =>
        _modules.TryGetValue(key, out summary);

    public void StoreModule(string key, StaticModuleSummary summary) => _modules[key] = summary;

    internal bool TryGetModuleInfo(string key, out ModuleInfoSnapshot? info) =>
        _moduleInfos.TryGetValue(key, out info);

    internal void StoreModuleInfo(string key, ModuleInfoSnapshot info) => _moduleInfos[key] = info;

    public StaticSemanticAnalysisCache CloneForSnapshot()
    {
        var clone = new StaticSemanticAnalysisCache();
        foreach (var pair in _modules)
            clone._modules[pair.Key] = pair.Value;
        foreach (var pair in _moduleInfos)
            clone._moduleInfos[pair.Key] = pair.Value;
        return clone;
    }
}

public sealed record StaticModuleSummary(
    string Uri,
    string SourceHash,
    string TypeCheckLevel,
    IReadOnlyList<StaticExportedSymbol> Exports,
    IReadOnlyList<StaticModuleEnum> Enums,
    IReadOnlyList<string> Notes);

public sealed record StaticExportedSymbol(
    string Name,
    string Kind,
    string? Identity,
    string Uri,
    int Line,
    int Column,
    string TypeName,
    string? ParameterSignature = null,
    int ParameterCount = 0,
    int RequiredParameterCount = 0,
    IReadOnlyList<string>? GenericParameters = null,
    bool IsAsync = false);

public sealed record StaticModuleEnum(
    string Name,
    string Uri,
    int Line,
    int Column,
    IReadOnlyList<(string Name, int Value, int Line, int Column)> Members,
    bool DomainClosed);
