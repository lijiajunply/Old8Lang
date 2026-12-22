using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;

namespace Old8Lang.LanguageServer.Services;

/// <summary>Partial implementation split from BindingResolver.</summary>
public sealed partial class BindingResolver
{

    private string? ResolveRelativePath(string currentFilePath, string moduleName)
    {
        var isRelative = moduleName.StartsWith("./", StringComparison.Ordinal) ||
                         moduleName.StartsWith("../", StringComparison.Ordinal) ||
                         moduleName.StartsWith(".\\", StringComparison.Ordinal) ||
                         moduleName.StartsWith("..\\", StringComparison.Ordinal) ||
                         Path.IsPathRooted(moduleName);
        if (!isRelative)
        {
            return null;
        }

        var baseDirectory = Path.GetDirectoryName(currentFilePath);
        if (string.IsNullOrEmpty(baseDirectory))
        {
            return null;
        }

        try
        {
            var combined = Path.GetFullPath(Path.IsPathRooted(moduleName)
                ? moduleName
                : Path.Combine(baseDirectory, moduleName));
            if (File.Exists(combined))
            {
                return combined;
            }

            if (!combined.EndsWith(".old8", StringComparison.OrdinalIgnoreCase))
            {
                var withExtension = combined + ".old8";
                if (File.Exists(withExtension))
                {
                    return withExtension;
                }
            }

            var init = Path.Combine(combined, "index.old8");
            if (File.Exists(init))
            {
                return init;
            }

            var initAlt = Path.Combine(combined, "__init__.old8");
            return File.Exists(initAlt) ? initAlt : combined;
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return null;
        }
    }

    private IndexedFile? TryLoadExternalFile(string path)
    {
        if (_externalFileCache.TryGetValue(path, out var cached))
        {
            return cached;
        }

        var loaded = WorkspaceIndex.TryParseFile(path);
        _externalFileCache[path] = loaded;
        return loaded;
    }

    private IndexedFile? FindFileByPath(string path)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return null;
        }

        foreach (var file in _files)
        {
            if (string.IsNullOrEmpty(file.FilePath))
            {
                continue;
            }

            try
            {
                if (string.Equals(Path.GetFullPath(file.FilePath), fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    return file;
                }
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 忽略非法路径
            }
        }

        return null;
    }

    private BindingResult? ResolveImportToken(IndexedFile file, ModuleImportInfo import, int tokenIndex)
    {
        var tokens = file.Tokens;
        _ = tokens[tokenIndex];

        foreach (var specifier in import.Specifiers)
        {
            if (BindingResolverSymbolHelper.IsTokenAt(tokens, tokenIndex, specifier.NameLocation))
            {
                var target = ResolveImport(file, import);
                if (target.TargetFile != null &&
                    target.TargetFile.Symbols.TryGetValue(specifier.Name, out var export) &&
                    export != null)
                {
                    return new BindingResult
                    {
                        Symbol = export,
                        DefinitionFile = target.TargetFile,
                        Kind = BindingKind.ImportedExport,
                        ProjectRoot = GetProject(target.TargetFile).Key,
                        ModuleName = import.ModuleName,
                        Import = import,
                        Specifier = specifier
                    };
                }

                return null;
            }

            if (BindingResolverSymbolHelper.IsTokenAt(tokens, tokenIndex, specifier.AliasLocation))
            {
                if (!specifier.HasExplicitAlias)
                {
                    var target = ResolveImport(file, import);
                    if (target.TargetFile != null &&
                        target.TargetFile.Symbols.TryGetValue(specifier.Name, out var export) &&
                        export != null)
                    {
                        return new BindingResult
                        {
                            Symbol = export,
                            DefinitionFile = target.TargetFile,
                            Kind = BindingKind.ImportedExport,
                            ProjectRoot = GetProject(target.TargetFile).Key,
                            ModuleName = import.ModuleName,
                            Import = import,
                            Specifier = specifier
                        };
                    }

                    return null;
                }

                return CreateAliasBinding(file, import, specifier);
            }
        }

        if (import.ModuleAlias != null && BindingResolverSymbolHelper.IsTokenAt(tokens, tokenIndex, import.ModuleAliasLocation))
        {
            var moduleSymbol = BindingResolverSymbolHelper.CreateModuleAliasSymbol(file, import);
            return new BindingResult
            {
                Symbol = moduleSymbol,
                DefinitionFile = file,
                Kind = BindingKind.ModuleAlias,
                ProjectRoot = GetProject(file).Key,
                ModuleName = import.ModuleName,
                Import = import
            };
        }

        return null;
    }

    private BindingResult? ResolveImportedName(IndexedFile file, string name)
    {
        for (var i = file.Imports.Count - 1; i >= 0; i--)
        {
            var import = file.Imports[i];
            if (import.IsDynamic)
            {
                continue;
            }

            if (import.IsSelective)
            {
                var specifier = import.Specifiers.FirstOrDefault(specifier =>
                    string.Equals(specifier.LocalName, name, StringComparison.Ordinal));
                if (specifier == null)
                {
                    continue;
                }

                var target = ResolveImport(file, import);
                if (target.TargetFile == null ||
                    !target.TargetFile.Symbols.TryGetValue(specifier.Name, out var export) ||
                    export == null)
                {
                    return null;
                }

                if (specifier.HasExplicitAlias)
                {
                    return CreateAliasBinding(file, import, specifier);
                }

                return new BindingResult
                {
                    Symbol = export,
                    DefinitionFile = target.TargetFile,
                    Kind = BindingKind.ImportedExport,
                    ProjectRoot = GetProject(target.TargetFile).Key,
                    ModuleName = import.ModuleName,
                    Import = import,
                    Specifier = specifier
                };
            }

            if (!string.IsNullOrEmpty(import.ModuleAlias))
            {
                continue;
            }

            var plainTarget = ResolveImport(file, import);
            if (plainTarget.TargetFile == null)
            {
                continue;
            }

            if (plainTarget.TargetFile.Symbols.TryGetValue(name, out var plainExport) && plainExport != null)
            {
                return new BindingResult
                {
                    Symbol = plainExport,
                    DefinitionFile = plainTarget.TargetFile,
                    Kind = BindingKind.ImportedExport,
                    ProjectRoot = GetProject(plainTarget.TargetFile).Key,
                    ModuleName = import.ModuleName,
                    Import = import
                };
            }
        }

        return null;
    }

    private BindingResult? ResolveModuleAliasMember(IndexedFile file, int tokenIndex)
    {
        var tokens = file.Tokens;
        if (tokenIndex < 2)
        {
            return null;
        }

        var memberToken = tokens[tokenIndex];
        if (tokens[tokenIndex - 1].Type is not (LangTokenType.Dot or LangTokenType.QuestionDot))
        {
            return null;
        }

        var receiverIndex = tokenIndex - 2;
        var receiverToken = tokens[receiverIndex];
        if (receiverToken.Type != LangTokenType.Identifier)
        {
            return null;
        }

        var receiverLine = Math.Max(0, receiverToken.Line - 1);
        var receiverBinding = ResolveToken(file, receiverIndex);
        if (receiverBinding is not { Kind: BindingKind.ModuleAlias })
        {
            // 没有解析为模块别名时，确认它不是被局部变量遮蔽的别名
            var localReceiver = FindViaSymbolFinder(file, receiverLine, receiverToken.Column);
            if (localReceiver != null && FindModuleBindingImport(file, localReceiver) == null)
            {
                return null;
            }

            if (receiverBinding == null)
            {
                return null;
            }

            if (receiverBinding.Kind != BindingKind.ModuleAlias)
            {
                return null;
            }
        }

        var import = receiverBinding.Import ??
                     file.Imports.LastOrDefault(i => !string.IsNullOrEmpty(i.ModuleAlias) &&
                                                     string.Equals(i.ModuleAlias, receiverToken.Value, StringComparison.Ordinal));
        if (import == null)
        {
            return null;
        }

        var target = ResolveImport(file, import);
        if (target.TargetFile == null ||
            !target.TargetFile.Symbols.TryGetValue(memberToken.Value, out var export) ||
            export == null)
        {
            return null;
        }

        return new BindingResult
        {
            Symbol = export,
            DefinitionFile = target.TargetFile,
            Kind = BindingKind.ModuleAliasMember,
            ProjectRoot = GetProject(target.TargetFile).Key,
            ModuleName = import.ModuleName,
            Import = import
        };
    }

    private BindingResult? ResolveImportedMember(IndexedFile file, int tokenIndex)
    {
        var tokens = file.Tokens;
        if (tokenIndex < 2 || tokens[tokenIndex - 1].Type is not (LangTokenType.Dot or LangTokenType.QuestionDot))
        {
            return null;
        }

        var receiverIndex = tokenIndex - 2;
        if (tokens[receiverIndex].Type != LangTokenType.Identifier)
        {
            return null;
        }

        var receiverBinding = ResolveToken(file, receiverIndex);
        if (receiverBinding == null)
        {
            return null;
        }

        var targetType = receiverBinding.Symbol;
        if (!TypeResolver.IsTypeDeclaration(targetType))
        {
            return null;
        }

        var found = TypeResolver.FindMember(
            targetType,
            tokens[tokenIndex].Value,
            file.Symbols,
            _workspace,
            file.Uri);
        if (found == null)
        {
            return null;
        }

        return CreateFromSymbol(file, found.Value.Member, BindingKind.Member);
    }

    private BindingResult? ResolveSpeculative(IndexedFile file, string name)
    {
        var project = GetProject(file);
        var candidates = new List<(IndexedFile File, SymbolInfo Symbol)>();

        foreach (var candidateFile in _files)
        {
            if (string.Equals(candidateFile.Uri, file.Uri, StringComparison.Ordinal))
            {
                continue;
            }

            var candidateProject = GetProject(candidateFile);
            if (!string.Equals(project.Key, candidateProject.Key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!candidateFile.TryGetSymbol(name, out var symbol) || symbol == null)
            {
                continue;
            }

            if (IsModuleAliasDeclaration(candidateFile, symbol.Location))
            {
                continue;
            }

            candidates.Add((candidateFile, symbol));
        }

        if (candidates.Count == 1)
        {
            var (definitionFile, symbol) = candidates[0];
            return new BindingResult
            {
                Symbol = symbol,
                DefinitionFile = definitionFile,
                Kind = BindingKind.Speculative,
                ProjectRoot = project.Key,
                IsSpeculative = true,
                Reason = "未找到显式 import，按同项目唯一同名顶层声明推测"
            };
        }

        return null;
    }

    private HashSet<string> CollectReferenceCandidateNames(IndexedFile file, BindingResult target)
    {
        var names = new HashSet<string>(StringComparer.Ordinal) { target.Symbol.Name };
        foreach (var import in file.Imports)
        {
            if (import.IsDynamic || import.IsSelective == false)
            {
                continue;
            }

            foreach (var specifier in import.Specifiers)
            {
                if (!specifier.HasExplicitAlias || string.IsNullOrEmpty(specifier.Alias))
                {
                    continue;
                }

                var resolvedImport = ResolveImport(file, import);
                if (resolvedImport.TargetFile != null &&
                    resolvedImport.TargetFile.Symbols.TryGetValue(specifier.Name, out var export) &&
                    export != null &&
                    string.Equals(BindingResult.BuildIdentity(export), target.ReferenceIdentity, StringComparison.Ordinal))
                {
                    names.Add(specifier.Alias);
                }
            }
        }

        return names;
    }

    /// <summary>
    /// 查找绑定到目标声明的全部引用（含/不含声明本身）。
    /// 只返回能证明绑定到同一目标的位置。
    /// </summary>
    public List<SourceLocation> FindReferences(BindingResult target, bool includeDeclaration, IndexedFile? restrictTo = null)
    {
        var results = new List<SourceLocation>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        IEnumerable<IndexedFile> files = restrictTo != null ? [restrictTo] : _files;
        foreach (var file in files)
        {
            var candidateNames = CollectReferenceCandidateNames(file, target);
            var tokens = file.Tokens;
            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Type != LangTokenType.Identifier ||
                    !candidateNames.Contains(token.Value))
                {
                    continue;
                }

                var binding = ResolveToken(file, i);
                if (binding == null || !binding.HasSameReferenceIdentity(target))
                {
                    continue;
                }

                var location = new SourceLocation
                {
                    Uri = file.Uri,
                    Line = Math.Max(0, token.Line - 1),
                    Column = token.Column,
                    EndLine = Math.Max(0, token.Line - 1),
                    EndColumn = token.Column + token.Value.Length
                };

                if (!includeDeclaration && BindingResolverSymbolHelper.IsSameLocation(location, target.Symbol.Location))
                {
                    continue;
                }

                var key = $"{location.Uri}|{location.Line}:{location.Column}";
                if (seen.Add(key))
                {
                    results.Add(location);
                }
            }
        }

        results.Sort((left, right) =>
        {
            var uriCompare = string.CompareOrdinal(left.Uri, right.Uri);
            if (uriCompare != 0)
            {
                return uriCompare;
            }

            var lineCompare = left.Line.CompareTo(right.Line);
            return lineCompare != 0 ? lineCompare : left.Column.CompareTo(right.Column);
        });

        return results;
    }
}
