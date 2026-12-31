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

public sealed record ImportedModuleInfo(string ModuleId, string ModulePrefix, BlockStatement Program,
    IReadOnlyCollection<string>? ImportedLocalNames = null);

/// <summary>
/// 模块图内各模块实际计算出的延迟静态字段键集合。根模块据此复用声明模块的判定，
/// 避免两套启发式在跨模块别名/通配导入上漂移。
/// </summary>
public sealed class DeferredStaticFieldRegistry
{
    private readonly Dictionary<string, HashSet<string>> _byModulePrefix = new(StringComparer.Ordinal);

    public void Publish(string modulePrefix, IEnumerable<string> keys) =>
        _byModulePrefix[modulePrefix] = new HashSet<string>(keys, StringComparer.Ordinal);

    public bool TryGet(string modulePrefix, out HashSet<string> keys)
    {
        if (_byModulePrefix.TryGetValue(modulePrefix, out var found))
        {
            keys = found;
            return true;
        }

        keys = [];
        return false;
    }
}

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
    ClassGraphFacts? ClassFacts = null,
    DeferredStaticFieldRegistry? DeferredStaticFields = null);
