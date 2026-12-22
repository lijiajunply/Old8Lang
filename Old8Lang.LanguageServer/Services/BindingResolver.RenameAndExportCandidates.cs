using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;

namespace Old8Lang.LanguageServer.Services;

/// <summary>Partial implementation split from BindingResolver.</summary>
public sealed partial class BindingResolver
{

    /// <summary>
    /// 收集可安全跨文件重命名的位置。遇到无法解析的同名引用、推测绑定或索引不完整时返回 false。
    /// </summary>
    public bool TryCollectRenameLocations(
        BindingResult target,
        out Dictionary<string, List<SourceLocation>> grouped,
        out string reason)
    {
        var collected = new Dictionary<string, List<SourceLocation>>(StringComparer.Ordinal);
        grouped = collected;
        reason = string.Empty;

        if (target.IsSpeculative)
        {
            reason = target.Reason ?? "推测绑定不能用于批量改写";
            return false;
        }

        if (_workspace != null && !_workspace.TryGetIndexCompleteness(out var completenessReason))
        {
            reason = completenessReason ?? "工作区索引不完整";
            return false;
        }

        var targetProject = target.DefinitionFile != null ? GetProject(target.DefinitionFile) : null;

        foreach (var file in _files)
        {
            var project = GetProject(file);
            var inTargetProject = project.Key.Length > 0 &&
                                  targetProject != null &&
                                  string.Equals(project.Key, targetProject.Key, StringComparison.OrdinalIgnoreCase);
            var importsTarget = target.DefinitionFile != null && ImportsModule(file, target.DefinitionFile);

            if (!inTargetProject && !importsTarget &&
                !string.Equals(file.Uri, target.Symbol.Location.Uri, StringComparison.Ordinal))
            {
                continue;
            }

            var tokens = file.Tokens;
            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Type != LangTokenType.Identifier ||
                    !string.Equals(token.Value, target.Symbol.Name, StringComparison.Ordinal))
                {
                    continue;
                }

                var binding = ResolveToken(file, i);
                if (binding != null && binding.HasSameIdentity(target))
                {
                    AddLocation(file, token);
                    continue;
                }

                if (binding != null)
                {
                    // 已证明绑定到其他符号（局部遮蔽、其他模块的同名导出等）
                    continue;
                }

                // 模块名 token / 命名参数键 / 局部声明本身不构成对目标的引用
                if (BindingResolverSymbolHelper.IsModuleNameToken(file, i) || BindingResolverSymbolHelper.IsNamedArgumentKey(tokens, i))
                {
                    continue;
                }

                if (BindingResolverSymbolHelper.IsLocalDeclarationAt(file, token.Value, Math.Max(0, token.Line - 1), token.Column))
                {
                    continue;
                }

                reason = $"无法解析 {file.Uri}:{token.Line}:{token.Column} 处对 '{token.Value}' 的绑定";
                return false;
            }
        }

        if (collected.Count == 0)
        {
            reason = "没有找到可重命名的位置";
            return false;
        }

        grouped = collected
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        return true;

        void AddLocation(IndexedFile file, LangToken token)
        {
            if (!collected.TryGetValue(file.Uri, out var list))
            {
                list = [];
                collected[file.Uri] = list;
            }

            var line = Math.Max(0, token.Line - 1);
            if (list.Any(existing => existing.Line == line && existing.Column == token.Column))
            {
                return;
            }

            list.Add(new SourceLocation
            {
                Uri = file.Uri,
                Line = line,
                Column = token.Column,
                EndLine = line,
                EndColumn = token.Column + token.Value.Length
            });
        }
    }

    private bool ImportsModule(IndexedFile file, IndexedFile moduleFile)
    {
        foreach (var import in file.Imports)
        {
            if (import.IsDynamic)
            {
                continue;
            }

            var target = ResolveImport(file, import);
            if (target.TargetFile != null &&
                string.Equals(target.TargetFile.Uri, moduleFile.Uri, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>当前文件通过实际 import 可见的符号（用于补全）</summary>
    public List<SymbolInfo> GetVisibleImportedSymbols(IndexedFile file)
    {
        var visible = new Dictionary<string, SymbolInfo>(StringComparer.Ordinal);

        foreach (var import in file.Imports)
        {
            if (import.IsDynamic)
            {
                continue;
            }

            if (import.IsSelective)
            {
                var target = ResolveImport(file, import);
                foreach (var specifier in import.Specifiers)
                {
                    if (target.TargetFile == null ||
                        !target.TargetFile.Symbols.TryGetValue(specifier.Name, out var export) ||
                        export == null)
                    {
                        continue;
                    }

                    visible[specifier.LocalName] = specifier.HasExplicitAlias
                        ? BindingResolverSymbolHelper.CreateAliasSymbol(this, file, import, specifier)
                        : export;
                }

                continue;
            }

            if (!string.IsNullOrEmpty(import.ModuleAlias))
            {
                visible[import.ModuleAlias] = BindingResolverSymbolHelper.CreateModuleAliasSymbol(file, import);
                continue;
            }

            if (IsPlainStandardLibraryImport(import))
            {
                var moduleBindingName = GetPlainModuleBindingName(import);
                if (!string.IsNullOrEmpty(moduleBindingName))
                {
                    visible[moduleBindingName] = BindingResolverSymbolHelper.CreateModuleAliasSymbol(file, import);
                }

                continue;
            }

            var plainTarget = ResolveImport(file, import);
            if (plainTarget.TargetFile == null)
            {
                continue;
            }

            foreach (var (name, symbol) in plainTarget.TargetFile.Symbols)
            {
                visible[name] = symbol;
            }
        }

        return [.. visible.Values];
    }

    /// <summary>解析指定名称对应的模块导出（供自动导入快速修复使用）</summary>
    public Dictionary<string, List<(IndexedFile File, SymbolInfo Symbol)>> GetExportCandidates(IndexedFile file, string name)
    {
        var result = new Dictionary<string, List<(IndexedFile, SymbolInfo)>>(StringComparer.Ordinal);
        var project = GetProject(file);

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

            if (candidateFile.TryGetSymbol(name, out var symbol) && symbol != null &&
                !IsModuleAliasDeclaration(candidateFile, symbol.Location))
            {
                if (!result.TryGetValue(candidateFile.Uri, out var list))
                {
                    list = [];
                    result[candidateFile.Uri] = list;
                }

                list.Add((candidateFile, symbol));
            }
        }

        return result;
    }

    /// <summary>已安装包入口的导出候选，模块说明符为包名（供自动导入与补全使用）</summary>
    public List<(string ModuleSpecifier, IndexedFile File, SymbolInfo Symbol)> GetPackageExportCandidates(
        IndexedFile file,
        string? name = null)
    {
        var result = new List<(string, IndexedFile, SymbolInfo)>();
        if (_workspace is null)
        {
            return result;
        }

        foreach (var package in _workspace.GetInstalledPackages(file.FilePath))
        {
            if (name != null)
            {
                if (package.Exports.TryGetValue(name, out var symbol) && symbol != null)
                {
                    result.Add((package.PackageName, package.EntryFile, symbol));
                }

                continue;
            }

            foreach (var (exportName, symbol) in package.Exports)
            {
                if (!string.IsNullOrEmpty(exportName) && symbol != null)
                {
                    result.Add((package.PackageName, package.EntryFile, symbol));
                }
            }
        }

        return result;
    }

    /// <summary>列出同项目内可供自动导入的全部顶层导出（供补全附加编辑使用）</summary>
    public List<(IndexedFile File, SymbolInfo Symbol)> GetAutoImportCandidates(IndexedFile file)
    {
        var result = new List<(IndexedFile File, SymbolInfo Symbol)>();
        var project = GetProject(file);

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

            foreach (var (name, symbol) in candidateFile.Symbols)
            {
                if (string.IsNullOrEmpty(name) ||
                    IsModuleAliasDeclaration(candidateFile, symbol.Location))
                {
                    continue;
                }

                result.Add((candidateFile, symbol));
            }
        }

        return result;
    }

    private SymbolInfo? FindViaSymbolFinder(IndexedFile file, int line, int column)
    {
        var document = ToDocument(file);
        return SymbolFinder.FindSymbolAtPosition(document, line, column, _workspace);
    }

    private DocumentParseResult ToDocument(IndexedFile file)
    {
        if (_documentCache.TryGetValue(file.Uri, out var cached))
        {
            return cached;
        }

        var document = CreateDocumentParseResult(file);
        _documentCache[file.Uri] = document;
        return document;
    }

    private static DocumentParseResult CreateDocumentParseResult(IndexedFile file)
    {
        return new DocumentParseResult
        {
            Uri = file.Uri,
            Text = file.Text,
            Tokens = file.Tokens,
            Ast = file.Ast,
            SymbolTable = file.Symbols,
            RootScope = file.RootScope,
            TopLevelCalls = file.TopLevelCalls,
            Version = 0,
            Diagnostics = []
        };
    }

    private static IndexedFile CreateIndexedFile(DocumentParseResult document)
    {
        return new IndexedFile
        {
            Uri = document.Uri,
            FilePath = TryGetFilePath(document.Uri),
            Text = document.Text,
            Tokens = document.Tokens ?? [],
            Symbols = document.SymbolTable ?? new Dictionary<string, SymbolInfo>(),
            RootScope = document.RootScope,
            TopLevelCalls = document.TopLevelCalls,
            Ast = document.Ast,
            Imports = ModuleImportExtractor.Extract(document.Ast, document.Tokens ?? [], document.Uri),
            IsOpen = true,
            Version = document.Version,
            DocumentVersion = document.DocumentVersion,
            Parsed = document.Ast != null,
            HasError = document.Ast == null && !string.IsNullOrWhiteSpace(document.Text)
        };
    }

    private static string? TryGetFilePath(string uri)
    {
        try
        {
            if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile)
            {
                return OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.From(uri).GetFileSystemPath();
            }
        }
        catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
            // 非文件 URI
        }

        return null;
    }

    private BindingResult CreateFromSymbol(IndexedFile file, SymbolInfo symbol, BindingKind kind)
    {
        var definitionFile = string.Equals(symbol.Location.Uri, file.Uri, StringComparison.Ordinal)
            ? file
            : FindFileByUri(symbol.Location.Uri) ?? TryLoadExternalFileByUri(symbol.Location.Uri);
        var projectRoot = definitionFile != null ? GetProject(definitionFile).Key : null;
        return new BindingResult
        {
            Symbol = symbol,
            DefinitionFile = definitionFile,
            Kind = kind,
            ProjectRoot = projectRoot
        };
    }

    private IndexedFile? TryLoadExternalFileByUri(string uri)
    {
        try
        {
            if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile)
            {
                var path = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.From(uri).GetFileSystemPath();
                return TryLoadExternalFile(path);
            }
        }
        catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
            // 忽略非文件 URI
        }

        return null;
    }

    private static bool IsModuleAliasDeclaration(IndexedFile file, SourceLocation location)
    {
        return file.Imports.Any(import =>
            (!string.IsNullOrEmpty(import.ModuleAlias) &&
             BindingResolverSymbolHelper.SameLocation(import.ModuleAliasLocation, location)) ||
            (IsPlainStandardLibraryImport(import) &&
             BindingResolverSymbolHelper.SameLocation(import.ModuleNameLocation, location)));
    }

    private static bool IsPlainStandardLibraryImport(ModuleImportInfo import)
    {
        return import.IsPlainImport &&
               !import.IsDynamic &&
               ModuleSystem.StandardLibrary.StandardLibraryRegistry
                   .GetLibraryInfo(import.ModuleName.Trim('"')) != null;
    }

    internal static string? GetPlainModuleBindingName(ModuleImportInfo import)
    {
        if (!import.IsPlainImport || import.IsDynamic)
        {
            return null;
        }

        var trimmed = import.ModuleName.Trim('"');
        var name = Path.GetFileNameWithoutExtension(trimmed);
        return string.IsNullOrEmpty(name) ? null : name;
    }

    private static ModuleImportInfo? FindModuleBindingImport(IndexedFile file, SymbolInfo symbol)
    {
        foreach (var import in file.Imports)
        {
            if (!string.IsNullOrEmpty(import.ModuleAlias))
            {
                if (BindingResolverSymbolHelper.SameLocation(import.ModuleAliasLocation, symbol.Location))
                {
                    return import;
                }

                if (symbol.Type == "module" &&
                    string.Equals(import.ModuleAlias, symbol.Name, StringComparison.Ordinal) &&
                    (symbol.ModuleName == null ||
                     string.Equals(import.ModuleName.Trim('"'), symbol.ModuleName, StringComparison.Ordinal)))
                {
                    return import;
                }
            }

            if (IsPlainStandardLibraryImport(import))
            {
                if (BindingResolverSymbolHelper.SameLocation(import.ModuleNameLocation, symbol.Location))
                {
                    return import;
                }

                if (symbol.Type == "module" &&
                    string.Equals(GetPlainModuleBindingName(import), symbol.Name, StringComparison.Ordinal) &&
                    string.Equals(import.ModuleName.Trim('"'), symbol.ModuleName, StringComparison.Ordinal))
                {
                    return import;
                }
            }
        }

        return null;
    }

    private BindingResult CreateAliasBinding(IndexedFile file, ModuleImportInfo import, ImportSpecifierInfo specifier)
    {
        var target = ResolveImport(file, import);
        SymbolInfo? export = null;
        if (target.TargetFile != null)
        {
            target.TargetFile.Symbols.TryGetValue(specifier.Name, out export);
        }

        return new BindingResult
        {
            Symbol = BindingResolverSymbolHelper.CreateAliasSymbol(this, file, import, specifier),
            DefinitionFile = file,
            Kind = BindingKind.ImportAlias,
            ProjectRoot = GetProject(file).Key,
            ModuleName = import.ModuleName,
            Import = import,
            Specifier = specifier,
            CanonicalIdentity = export == null ? null : BindingResult.BuildIdentity(export)
        };
    }
}
