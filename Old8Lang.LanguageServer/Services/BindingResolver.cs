using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.ModuleSystem.Resolution;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 符号绑定的来源类别。
/// </summary>
public enum BindingKind
{
    /// <summary>本文件内的局部变量、参数或成员</summary>
    Local,

    /// <summary>本文件的顶层声明</summary>
    TopLevel,

    /// <summary>经 import 绑定到另一模块的导出</summary>
    ImportedExport,

    /// <summary>选择性导入的显式别名（本地绑定）</summary>
    ImportAlias,

    /// <summary>模块别名（<c>import "mod" as m</c> 的 <c>m</c>）</summary>
    ModuleAlias,

    /// <summary>经模块别名访问的成员（<c>m.foo</c> 的 <c>foo</c>）</summary>
    ModuleAliasMember,

    /// <summary>经成员链解析到的成员（可能跨文件，可能来自导入的类）</summary>
    Member,

    /// <summary>没有显式导入，按同项目唯一同名声明推测</summary>
    Speculative
}

/// <summary>
/// 一次符号解析的结果。声明身份由定义位置（项目、模块 URI、行列、种类、名称）唯一确定。
/// </summary>
public sealed class BindingResult
{
    public required SymbolInfo Symbol { get; init; }
    public IndexedFile? DefinitionFile { get; init; }
    public required BindingKind Kind { get; init; }
    public string? ProjectRoot { get; init; }
    public bool IsSpeculative { get; init; }
    public string? ModuleName { get; init; }
    public ModuleImportInfo? Import { get; init; }
    public ImportSpecifierInfo? Specifier { get; init; }
    public string? Reason { get; init; }

    /// <summary>声明是否位于本文件内且仅在本文件作用域可见</summary>
    public bool IsFileLocal => Kind is BindingKind.Local or BindingKind.ImportAlias or BindingKind.ModuleAlias;

    /// <summary>是否允许据此跨文件改写（推测与不完整来源一律拒绝）</summary>
    public bool AllowsCrossFileRewrite => !IsSpeculative;

    /// <summary>声明身份（定义 URI + 位置 + 种类 + 名称）</summary>
    public string Identity =>
        Old8Lang.Semantic.SemanticSymbolIdentity.Build(
            Symbol.Location.Uri, Symbol.Location.Line, Symbol.Location.Column, Symbol.Kind.ToString(), Symbol.Name);

    /// <summary>引用目标身份：导入别名指向被导入的导出声明，其余等同 Identity。</summary>
    public string ReferenceIdentity => CanonicalIdentity ?? Identity;

    /// <summary>导入别名所指向的原始导出声明身份（非别名绑定为空）。</summary>
    public string? CanonicalIdentity { get; init; }

    public bool HasSameIdentity(BindingResult other)
    {
        return string.Equals(Identity, other.Identity, StringComparison.Ordinal);
    }

    /// <summary>是否指向同一原始声明（跨导入别名仍视为同一引用目标）。</summary>
    public bool HasSameReferenceIdentity(BindingResult other)
    {
        return string.Equals(ReferenceIdentity, other.ReferenceIdentity, StringComparison.Ordinal);
    }

    public static string BuildIdentity(SymbolInfo symbol) =>
        Old8Lang.Semantic.SemanticSymbolIdentity.Build(
            symbol.Location.Uri, symbol.Location.Line, symbol.Location.Column, symbol.Kind.ToString(), symbol.Name);
}

/// <summary>
/// 一次 import 模块解析的结果。
/// </summary>
public sealed record ImportTargetResolution(
    IndexedFile? TargetFile,
    string? ResolvedPath,
    string? FailureReason)
{
    public bool IsResolved => TargetFile != null;
}

/// <summary>
/// 项目感知的符号绑定解析器：按词法作用域、实际 import 与模块导出解析，
/// 独立脚本只提供同项目唯一候选的“推测”绑定（可导航，不可据此批量改写）。
/// 定义、引用、补全、诊断与重命名应共享本解析器的结果。
/// </summary>
public sealed class BindingResolver
{
    private readonly WorkspaceIndex? _workspace;
    private readonly List<IndexedFile> _files;
    private readonly IReadOnlyList<string> _roots;
    private readonly Dictionary<string, ProjectContext> _projectCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DocumentParseResult> _documentCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImportTargetResolution> _importTargetCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IndexedFile?> _externalFileCache = new(StringComparer.Ordinal);
    private readonly ModuleResolver _moduleResolver = new();

    public BindingResolver(WorkspaceIndex? workspace, IndexedFile? currentFile)
    {
        _workspace = workspace;
        _files = workspace?.GetFiles().ToList() ?? [];
        if (currentFile != null)
        {
            var index = _files.FindIndex(file => string.Equals(file.Uri, currentFile.Uri, StringComparison.Ordinal));
            if (index >= 0)
            {
                _files[index] = currentFile;
            }
            else
            {
                _files.Add(currentFile);
            }
        }

        _roots = workspace?.Roots.ToList() ?? [];
    }

    /// <summary>从当前文档与工作区索引构造解析器</summary>
    public static BindingResolver ForDocument(
        DocumentParseResult document,
        WorkspaceIndex? workspace)
    {
        var current = CreateIndexedFile(document);
        return new BindingResolver(workspace, current);
    }

    /// <summary>从工作区索引中按 URI 解析</summary>
    public static BindingResolver ForFile(string uri, WorkspaceIndex workspace)
    {
        var current = workspace.GetFiles().FirstOrDefault(file => string.Equals(file.Uri, uri, StringComparison.Ordinal));
        return new BindingResolver(workspace, current);
    }

    public IReadOnlyList<IndexedFile> Files => _files;

    public IndexedFile? FindFileByUri(string uri)
    {
        return _files.FirstOrDefault(file => string.Equals(file.Uri, uri, StringComparison.Ordinal));
    }

    /// <summary>当前文件的项目上下文</summary>
    public ProjectContext GetProject(IndexedFile file)
    {
        if (_projectCache.TryGetValue(file.Uri, out var context))
        {
            return context;
        }

        context = ProjectContextResolver.Resolve(file.FilePath, _roots);
        _projectCache[file.Uri] = context;
        return context;
    }

    /// <summary>按 0-based 位置查找 token 并解析绑定</summary>
    public BindingResult? ResolveAt(IndexedFile file, int line, int column)
    {
        var tokenIndex = FindTokenIndexAt(file.Tokens, line, column);
        if (tokenIndex < 0)
        {
            return null;
        }

        return ResolveToken(file, tokenIndex);
    }

    /// <summary>按 token 索引解析绑定</summary>
    public BindingResult? ResolveToken(IndexedFile file, int tokenIndex)
    {
        var tokens = file.Tokens;
        if (tokenIndex < 0 || tokenIndex >= tokens.Count)
        {
            return null;
        }

        var token = tokens[tokenIndex];
        var line = Math.Max(0, token.Line - 1);
        var column = token.Column;

        if (token.Type == LangTokenType.This || token.Type == LangTokenType.Super)
        {
            var special = FindViaSymbolFinder(file, line, column);
            return special == null ? null : CreateFromSymbol(file, special, BindingKind.Member);
        }

        if (token.Type != LangTokenType.Identifier)
        {
            return null;
        }

        // 命名参数键 / 字典字面量键不是对同名符号的引用（参数声明本身除外）
        if (IsNamedArgumentKey(tokens, tokenIndex) &&
            !IsDeclarationAt(file, token.Value, line, column))
        {
            return null;
        }

        // 1. import 语句内部的标识符（导出名、别名、模块别名）
        var import = FindImportAt(file, line, column);
        if (import != null)
        {
            return ResolveImportToken(file, import, tokenIndex);
        }

        // 2. 成员访问：先尝试模块别名，再尝试已导入/已知类型的成员链
        if (tokenIndex > 0 && tokens[tokenIndex - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot)
        {
            var aliasMember = ResolveModuleAliasMember(file, tokenIndex);
            if (aliasMember != null)
            {
                return aliasMember;
            }

            var importedMember = ResolveImportedMember(file, tokenIndex);
            if (importedMember != null)
            {
                return importedMember;
            }

            var member = FindViaSymbolFinder(file, line, column);
            return member == null ? null : CreateFromSymbol(file, member, BindingKind.Member);
        }

        // 3. 词法作用域与本文件顶层声明
        var local = FindViaSymbolFinder(file, line, column);
        if (local != null)
        {
            var importForAlias = FindModuleBindingImport(file, local);
            if (importForAlias != null)
            {
                return new BindingResult
                {
                    Symbol = local,
                    DefinitionFile = file,
                    Kind = BindingKind.ModuleAlias,
                    ProjectRoot = GetProject(file).Key,
                    Import = importForAlias,
                    ModuleName = importForAlias.ModuleName
                };
            }

            var kind = local.IsTopLevel && IsDefinedInFile(file, local)
                ? BindingKind.TopLevel
                : BindingKind.Local;
            return CreateFromSymbol(file, local, kind);
        }

        // 4. 本文件实际 import 带来的名称（后导入覆盖先导入）
        var imported = ResolveImportedName(file, token.Value);
        if (imported != null)
        {
            return imported;
        }

        // 5. 独立脚本：同项目唯一同名顶层声明的推测绑定
        return ResolveSpeculative(file, token.Value);
    }

    /// <summary>
    /// 按名称解析在指定位置可见的绑定（不要求该位置存在同名 token），供重命名冲突检查使用。
    /// </summary>
    public BindingResult? ResolveNameAt(IndexedFile file, int line, int column, string name)
    {
        var scope = file.RootScope?.FindInnermostScope(line, column);
        if (scope != null)
        {
            var resolved = scope.Resolve(name, line, column);
            if (resolved != null)
            {
                var importForAlias = FindModuleBindingImport(file, resolved);
                if (importForAlias != null)
                {
                    return new BindingResult
                    {
                        Symbol = resolved,
                        DefinitionFile = file,
                        Kind = BindingKind.ModuleAlias,
                        ProjectRoot = GetProject(file).Key,
                        Import = importForAlias,
                        ModuleName = importForAlias.ModuleName
                    };
                }

                var kind = resolved.IsTopLevel && IsDefinedInFile(file, resolved)
                    ? BindingKind.TopLevel
                    : BindingKind.Local;
                return CreateFromSymbol(file, resolved, kind);
            }
        }
        else if (file.Symbols.TryGetValue(name, out var topLevel) && topLevel != null)
        {
            return CreateFromSymbol(file, topLevel, BindingKind.TopLevel);
        }

        var imported = ResolveImportedName(file, name);
        if (imported != null)
        {
            return imported;
        }

        return ResolveSpeculative(file, name);
    }

    /// <summary>解析 import 语句指向的模块文件（项目内文件或磁盘上的外部模块）</summary>
    public ImportTargetResolution ResolveImport(IndexedFile file, ModuleImportInfo import)
    {
        var key = $"{file.Uri}|{import.ModuleName}";
        if (_importTargetCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var result = ResolveImportCore(file, import.ModuleName);
        _importTargetCache[key] = result;
        return result;
    }

    private ImportTargetResolution ResolveImportCore(IndexedFile file, string moduleName)
    {
        if (string.IsNullOrWhiteSpace(moduleName))
        {
            return new ImportTargetResolution(null, null, "模块名为空");
        }

        string? resolvedPath = null;

        // 1. 与运行时一致：复用 ModuleResolver 解析标准库、包与本地文件
        if (!string.IsNullOrEmpty(file.FilePath))
        {
            try
            {
                var resolved = _moduleResolver.ResolveModule(moduleName, file.FilePath);
                if (resolved.IsSuccess &&
                    resolved.ModuleType != ModuleType.StandardLibrary &&
                    !string.IsNullOrEmpty(resolved.ResolvedPath))
                {
                    resolvedPath = Path.GetFullPath(resolved.ResolvedPath);
                }
            }
            catch
            {
                // 继续尝试工作区内的相对路径解析
            }
        }

        if (resolvedPath != null)
        {
            var indexed = FindFileByPath(resolvedPath);
            if (indexed != null)
            {
                return new ImportTargetResolution(indexed, resolvedPath, null);
            }

            var external = TryLoadExternalFile(resolvedPath);
            if (external != null)
            {
                return new ImportTargetResolution(external, resolvedPath, null);
            }

            return new ImportTargetResolution(null, resolvedPath, null);
        }

        // 2. 相对/绝对路径直接对照索引
        if (!string.IsNullOrEmpty(file.FilePath))
        {
            var candidate = ResolveRelativePath(file.FilePath, moduleName);
            if (candidate != null)
            {
                var indexed = FindFileByPath(candidate);
                if (indexed != null)
                {
                    return new ImportTargetResolution(indexed, candidate, null);
                }

                var external = TryLoadExternalFile(candidate);
                if (external != null)
                {
                    return new ImportTargetResolution(external, candidate, null);
                }
            }
        }

        // 3. 项目内按相对路径/模块名匹配（兼容未保存与虚拟 URI）
        var project = GetProject(file);
        var normalized = NormalizeModuleName(moduleName);
        var normalizedWithExt = normalized.EndsWith(".old8", StringComparison.OrdinalIgnoreCase)
            ? normalized
            : normalized + ".old8";

        var suffixMatches = new List<IndexedFile>();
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

            if (MatchesModulePath(candidateFile, project.RootDirectory, normalized, normalizedWithExt))
            {
                suffixMatches.Add(candidateFile);
            }
        }

        if (suffixMatches.Count > 0)
        {
            if (suffixMatches.Count == 1)
            {
                return new ImportTargetResolution(suffixMatches[0], suffixMatches[0].FilePath, null);
            }

            var exact = suffixMatches
                .Where(candidateFile => !string.IsNullOrEmpty(candidateFile.FilePath) &&
                                        !string.IsNullOrEmpty(project.RootDirectory))
                .FirstOrDefault(candidateFile =>
                {
                    try
                    {
                        var relative = Path.GetRelativePath(project.RootDirectory!, candidateFile.FilePath!)
                            .Replace('\\', '/');
                        return string.Equals(relative, normalizedWithExt, StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(relative, normalized, StringComparison.OrdinalIgnoreCase);
                    }
                    catch
                    {
                        return false;
                    }
                });
            if (exact != null)
            {
                return new ImportTargetResolution(exact, exact.FilePath, null);
            }

            return new ImportTargetResolution(null, null, $"模块 '{moduleName}' 在同一项目中匹配到多个文件");
        }

        return new ImportTargetResolution(null, null, null);
    }

    private bool MatchesModulePath(
        IndexedFile candidateFile,
        string? projectRoot,
        string normalized,
        string normalizedWithExt)
    {
        if (!string.IsNullOrEmpty(candidateFile.FilePath) && !string.IsNullOrEmpty(projectRoot))
        {
            try
            {
                var relative = Path.GetRelativePath(projectRoot, candidateFile.FilePath)
                    .Replace('\\', '/');
                if (string.Equals(relative, normalized, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(relative, normalizedWithExt, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch
            {
                // 忽略相对路径计算失败
            }
        }

        return candidateFile.Uri.EndsWith("/" + normalizedWithExt, StringComparison.OrdinalIgnoreCase) ||
               candidateFile.Uri.EndsWith("/" + normalized, StringComparison.OrdinalIgnoreCase);
    }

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
        catch
        {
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
        catch
        {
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
            catch
            {
                // 忽略非法路径
            }
        }

        return null;
    }

    private BindingResult? ResolveImportToken(IndexedFile file, ModuleImportInfo import, int tokenIndex)
    {
        var tokens = file.Tokens;
        var token = tokens[tokenIndex];

        foreach (var specifier in import.Specifiers)
        {
            if (IsTokenAt(tokens, tokenIndex, specifier.NameLocation))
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

            if (IsTokenAt(tokens, tokenIndex, specifier.AliasLocation))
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

        if (import.ModuleAlias != null && IsTokenAt(tokens, tokenIndex, import.ModuleAliasLocation))
        {
            var moduleSymbol = CreateModuleAliasSymbol(file, import);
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

        if (candidates.Count > 1)
        {
            return null;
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

                if (!includeDeclaration && IsSameLocation(location, target.Symbol.Location))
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
                if (IsModuleNameToken(file, i) || IsNamedArgumentKey(tokens, i))
                {
                    continue;
                }

                if (IsLocalDeclarationAt(file, token.Value, Math.Max(0, token.Line - 1), token.Column))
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
                        ? CreateAliasSymbol(file, import, specifier)
                        : export;
                }

                continue;
            }

            if (!string.IsNullOrEmpty(import.ModuleAlias))
            {
                visible[import.ModuleAlias] = CreateModuleAliasSymbol(file, import);
                continue;
            }

            if (IsPlainStandardLibraryImport(import))
            {
                var moduleBindingName = GetPlainModuleBindingName(import);
                if (!string.IsNullOrEmpty(moduleBindingName))
                {
                    visible[moduleBindingName] = CreateModuleAliasSymbol(file, import);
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

        return visible.Values.ToList();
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
        catch
        {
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
        catch
        {
            // 忽略非文件 URI
        }

        return null;
    }

    private static bool IsModuleAliasDeclaration(IndexedFile file, SourceLocation location)
    {
        return file.Imports.Any(import =>
            (!string.IsNullOrEmpty(import.ModuleAlias) &&
             SameLocation(import.ModuleAliasLocation, location)) ||
            (IsPlainStandardLibraryImport(import) &&
             SameLocation(import.ModuleNameLocation, location)));
    }

    private static bool IsPlainStandardLibraryImport(ModuleImportInfo import)
    {
        return import.IsPlainImport &&
               !import.IsDynamic &&
               Old8Lang.ModuleSystem.StandardLibrary.StandardLibraryRegistry
                   .GetLibraryInfo(import.ModuleName.Trim('"')) != null;
    }

    private static string? GetPlainModuleBindingName(ModuleImportInfo import)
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
                if (SameLocation(import.ModuleAliasLocation, symbol.Location))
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
                if (SameLocation(import.ModuleNameLocation, symbol.Location))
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
            Symbol = CreateAliasSymbol(file, import, specifier),
            DefinitionFile = file,
            Kind = BindingKind.ImportAlias,
            ProjectRoot = GetProject(file).Key,
            ModuleName = import.ModuleName,
            Import = import,
            Specifier = specifier,
            CanonicalIdentity = export == null ? null : BindingResult.BuildIdentity(export)
        };
    }

    private SymbolInfo CreateAliasSymbol(IndexedFile file, ModuleImportInfo import, ImportSpecifierInfo specifier)
    {
        SymbolInfo? export = null;
        var target = ResolveImport(file, import);
        if (target.TargetFile != null)
        {
            target.TargetFile.Symbols.TryGetValue(specifier.Name, out export);
        }

        return new SymbolInfo
        {
            Name = specifier.Alias,
            Kind = export?.Kind ?? SymbolKind.Variable,
            Type = export?.Type,
            Location = specifier.AliasLocation,
            Documentation = export?.Documentation ?? $"Imported from {import.ModuleName}",
            Parent = export?.Parent,
            AccessModifier = export?.AccessModifier ?? AccessModifier.Public,
            IsStatic = export?.IsStatic ?? false,
            BaseClassName = export?.BaseClassName,
            InterfaceNames = export?.InterfaceNames.ToList() ?? [],
            MixinNames = export?.MixinNames.ToList() ?? [],
            IsInterface = export?.IsInterface ?? false,
            IsAbstract = export?.IsAbstract ?? false,
            IsMixin = export?.IsMixin ?? false,
            HasExplicitTypeAnnotation = export?.HasExplicitTypeAnnotation ?? false,
            GenericParameters = export?.GenericParameters.ToList() ?? [],
            Parameters = export?.Parameters.ToList() ?? [],
            Members = export?.Members ?? new Dictionary<string, SymbolInfo>()
        };
    }

    private SymbolInfo CreateModuleAliasSymbol(IndexedFile file, ModuleImportInfo import)
    {
        var bindingName = import.ModuleAlias ?? GetPlainModuleBindingName(import) ?? string.Empty;
        var location = !string.IsNullOrEmpty(import.ModuleAlias)
            ? import.ModuleAliasLocation
            : import.ModuleNameLocation;
        return new SymbolInfo
        {
            Name = bindingName,
            // 与 SymbolTableBuilder 对模块别名的声明保持一致，确保声明位置可比较
            Kind = SymbolKind.Variable,
            Type = "module",
            ModuleName = import.ModuleName,
            Location = location,
            Documentation = $"Imported module: {import.ModuleName}"
        };
    }

    private static bool IsDefinedInFile(IndexedFile file, SymbolInfo symbol)
    {
        return string.Equals(symbol.Location.Uri, file.Uri, StringComparison.Ordinal);
    }

    private static ModuleImportInfo? FindImportAt(IndexedFile file, int line, int column)
    {
        foreach (var import in file.Imports)
        {
            if (!import.IsDynamic && import.ContainsPosition(line, column))
            {
                return import;
            }
        }

        return null;
    }

    private static bool IsTokenAt(List<LangToken> tokens, int tokenIndex, SourceLocation location)
    {
        var token = tokens[tokenIndex];
        return token.Line - 1 == location.Line && token.Column == location.Column;
    }

    private static bool IsModuleNameToken(IndexedFile file, int tokenIndex)
    {
        var token = file.Tokens[tokenIndex];
        var line = token.Line - 1;
        var column = token.Column;
        return file.Imports.Any(import =>
            import.ContainsPosition(line, column) &&
            import.ModuleNameLocation.Line == line &&
            import.ModuleNameLocation.Column == column);
    }

    private static bool IsNamedArgumentKey(List<LangToken> tokens, int index)
    {
        if (index + 1 >= tokens.Count || tokens[index + 1].Type != LangTokenType.Colon || index == 0)
        {
            return false;
        }

        return tokens[index - 1].Type is LangTokenType.LeftParen or LangTokenType.LeftBrace or LangTokenType.Comma;
    }

    private static bool IsLocalDeclarationAt(IndexedFile file, string name, int line, int column)
    {
        if (file.RootScope == null)
        {
            return false;
        }

        var innermost = file.RootScope.FindInnermostScope(line, column);
        for (var scope = innermost; scope != null; scope = scope.Parent)
        {
            foreach (var declaration in scope.AllDeclarations)
            {
                if (declaration.Name == name &&
                    declaration.Location.Line == line &&
                    declaration.Location.Column == column)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsDeclarationAt(IndexedFile file, string name, int line, int column)
    {
        if (file.RootScope == null)
        {
            return false;
        }

        var innermost = file.RootScope.FindInnermostScope(line, column);
        for (var scope = innermost; scope != null; scope = scope.Parent)
        {
            foreach (var declaration in scope.AllDeclarations)
            {
                if (declaration.Name == name &&
                    declaration.Location.Line == line &&
                    declaration.Location.Column == column)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static int FindTokenIndexAt(List<LangToken> tokens, int line, int column)
    {
        var targetLine = line + 1;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Line != targetLine)
            {
                continue;
            }

            var start = token.Column;
            var end = token.Column + Math.Max(0, token.Value.Length - 1);
            if (column >= start && column <= end)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool SameLocation(SourceLocation left, SourceLocation right)
    {
        return left.Uri == right.Uri && left.Line == right.Line && left.Column == right.Column;
    }

    private static bool IsSameLocation(SourceLocation left, SourceLocation right)
    {
        return left.Uri == right.Uri && left.Line == right.Line && left.Column == right.Column;
    }

    private static string NormalizeModuleName(string moduleName)
    {
        var normalized = moduleName.Replace('\\', '/').Trim();
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        return normalized;
    }
}
