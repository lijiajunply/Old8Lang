using Old8Lang.AST.Statement;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Interpreter;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public enum ModuleExportKind
{
    Function,
    Class,
    Variable,
    Enum,
    TypeAlias
}

public sealed record ImportedModuleSymbol(string ModuleId, string ModulePrefix, string Name);

public sealed record ImportedModuleRef(
    string ModuleId,
    string ModulePrefix,
    IReadOnlyDictionary<string, ModuleExportKind> Exports);

public sealed record StandardImportedSymbol(string LibraryName, string MemberName);

public sealed record ChildModuleInfo(string ModuleId);

public sealed record ImportedModuleInfo(string ModuleId, string ModulePrefix, BlockStatement Program);

public sealed class ModuleImportBindings
{
    public Dictionary<string, ImportedModuleSymbol> Functions { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, ImportedModuleSymbol> Classes { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, ImportedModuleSymbol> Variables { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, ImportedModuleSymbol> Enums { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, ImportedModuleRef> ModuleAliases { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> StandardAliases { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, StandardImportedSymbol> StandardMembers { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, ImportedModuleInfo> ImportedModules { get; } = new(StringComparer.Ordinal);
}

public sealed record RoslynPersistedOptions(
    string? Namespace,
    string EntryClassName,
    Old8Lang.Compiler.Persistence.DllOutputKind OutputKind,
    bool EmitDslBootstrap,
    string? SourcePath,
    string? SourceDirectory,
    string? DslDependenciesJson);

public sealed record CSharpTranspilerOptions(
    string ModuleId = "root",
    string ModulePrefix = "",
    bool IsRootModule = true,
    ModuleImportBindings? Imports = null,
    IReadOnlyList<ChildModuleInfo>? ChildModules = null,
    StandardLibraryCatalog? StandardLibraries = null,
    ILangInterpreter? Interpreter = null,
    string? ModuleClassName = null,
    RoslynPersistedOptions? Persisted = null,
    ClassGraphFacts? ClassFacts = null);
