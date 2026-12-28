using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.ModuleSystem.Resolution;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;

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
        Semantic.SemanticSymbolIdentity.Build(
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
        Semantic.SemanticSymbolIdentity.Build(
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
public sealed partial class BindingResolver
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
        var tokenIndex = BindingResolverSymbolHelper.FindTokenIndexAt(file.Tokens, line, column);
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

        if (token.Type is LangTokenType.This or LangTokenType.Super)
        {
            var special = FindViaSymbolFinder(file, line, column);
            return special == null ? null : CreateFromSymbol(file, special, BindingKind.Member);
        }

        if (token.Type != LangTokenType.Identifier)
        {
            return null;
        }

        if (NamedArgumentShorthandBindings.Find(file, tokenIndex) is not null)
            return NamedArgumentShorthandBindings.ResolveValue(this, file, tokenIndex);

        // 命名参数键 / 字典字面量键不是对同名符号的引用（参数声明本身除外）
        if (BindingResolverSymbolHelper.IsNamedArgumentKey(tokens, tokenIndex) &&
            !BindingResolverSymbolHelper.IsDeclarationAt(file, token.Value, line, column))
        {
            return null;
        }

        // 1. import 语句内部的标识符（导出名、别名、模块别名）
        var import = BindingResolverSymbolHelper.FindImportAt(file, line, column);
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

            var kind = local.IsTopLevel && BindingResolverSymbolHelper.IsDefinedInFile(file, local)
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

                var kind = resolved.IsTopLevel && BindingResolverSymbolHelper.IsDefinedInFile(file, resolved)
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
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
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
        var normalized = BindingResolverSymbolHelper.NormalizeModuleName(moduleName);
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
                    catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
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
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 忽略相对路径计算失败
            }
        }

        return candidateFile.Uri.EndsWith("/" + normalizedWithExt, StringComparison.OrdinalIgnoreCase) ||
               candidateFile.Uri.EndsWith("/" + normalized, StringComparison.OrdinalIgnoreCase);
    }
}

