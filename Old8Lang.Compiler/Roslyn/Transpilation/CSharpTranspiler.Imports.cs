using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private readonly Dictionary<string, HashSet<string>> _standardExportCache = new(StringComparer.Ordinal);

    private void InitializeStandardImports()
    {
        foreach (var statement in _program.ImportStatements.Concat(_program.OtherStatements))
        {
            if (statement is not ImportStatement import) continue;
            var libraryName = import.ImportString;
            if (!_standardLibraries.IsStandardLibrary(libraryName)) continue;
            if (import.ModuleAlias is { } alias)
            {
                _imports.StandardAliases[alias] = libraryName;
                continue;
            }

            if (import.FromClause && import.Specifiers.Count > 0)
            {
                foreach (var specifier in import.Specifiers)
                {
                    if (!GetStandardExports(libraryName).Contains(specifier.Name))
                    {
                        throw new ImportError(import.Position, libraryName,
                            $"模块 '{libraryName}' 中未找到符号 '{specifier.Name}'");
                    }

                    _imports.StandardMembers[specifier.Alias] =
                        new StandardImportedSymbol(libraryName, specifier.Name);
                }

                continue;
            }

            if (import.FromClause)
            {
                foreach (var export in GetStandardExports(libraryName))
                {
                    _imports.StandardMembers[export] = new StandardImportedSymbol(libraryName, export);
                }

                continue;
            }

            _imports.StandardAliases[libraryName] = libraryName;
        }
    }

    private HashSet<string> GetStandardExports(string libraryName)
    {
        if (_standardExportCache.TryGetValue(libraryName, out var cached)) return cached;
        var exports = new HashSet<string>(StringComparer.Ordinal);
        var info = _standardLibraries.GetLibraryInfo(libraryName);
        if (info?.SourceCode is null)
        {
            var manager = new VariateManager
            {
                StandardLibraries = _standardLibraries,
                Interpreter = _interpreter
            };
            if (StandardLibraryLoader.TryLoadStandardLibrary(libraryName, manager, out var module) &&
                module is Old8Lang.AST.Expression.ModuleObjects.UnifiedModule unified)
            {
                foreach (var symbol in unified.GetExportedSymbols()) exports.Add(symbol);
            }
        }

        _standardExportCache[libraryName] = exports;
        return exports;
    }
}
