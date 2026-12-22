using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 工作区索引中的一个文件快照。
/// </summary>
public sealed class IndexedFile
{
    /// <summary>文件 URI（LSP 形式）</summary>
    public required string Uri { get; init; }

    /// <summary>文件系统路径；内存中的未保存文档为 null</summary>
    public string? FilePath { get; init; }

    /// <summary>文件内容</summary>
    public required string Text { get; init; }

    /// <summary>词法分析结果</summary>
    public required List<LangToken> Tokens { get; init; }

    /// <summary>顶层符号表（函数、类、全局变量）</summary>
    public required Dictionary<string, SymbolInfo> Symbols { get; init; }

    /// <summary>词法作用域树根结点（供跨文件分析与作用域过滤使用）</summary>
    public SymbolScope? RootScope { get; init; }

    /// <summary>顶层脚本作用域中的直接调用点列表（供跨文件 Call Hierarchy 使用）</summary>
    public List<CallSite> TopLevelCalls { get; init; } = [];

    /// <summary>顶层 import 语句的静态索引信息（按源码顺序）</summary>
    public List<ModuleImportInfo> Imports { get; init; } = [];

    /// <summary>语法树（供导入提取与跨文件分析使用；解析失败时为 null）</summary>
    public BlockStatement? Ast { get; init; }

    /// <summary>该快照是否来自已打开（可能未保存）的编辑器文档</summary>
    public bool IsOpen { get; init; }

    /// <summary>打开文档的内部版本号（磁盘快照为 0）</summary>
    public long Version { get; init; }

    /// <summary>打开文档的 LSP 客户端版本号（磁盘快照为 null）</summary>
    public int? DocumentVersion { get; init; }

    /// <summary>磁盘文件长度（仅磁盘快照有效）</summary>
    internal long Length { get; init; }

    /// <summary>磁盘文件最后写入时间（仅磁盘快照有效）</summary>
    internal DateTime LastWriteUtc { get; init; }

    /// <summary>是否成功完成语法分析</summary>
    public bool Parsed { get; init; }

    /// <summary>词法或语法分析是否失败（用于跨文件改写的索引完整性判定）</summary>
    public bool HasError { get; init; }

    /// <summary>在顶层符号表中查找符号</summary>
    public bool TryGetSymbol(string name, [NotNullWhen(true)] out SymbolInfo? symbol)
    {
        if (Symbols.TryGetValue(name, out symbol) && symbol is not null)
            return true;
        symbol = null;
        return false;
    }

    /// <summary>该文件是否声明了同名顶层符号（用于跨文件歧义判定）</summary>
    public bool DeclaresGlobal(string name) => Symbols.ContainsKey(name);
}

/// <summary>
/// 工作区索引服务 - 为跨文件查找引用、重命名、工作区符号和代码镜头提供数据。
///
/// 索引来源有两类：
/// 1. 工作区根目录下所有 <c>*.old8</c> 文件（按修改时间和长度缓存）；
/// 2. <see cref="DocumentManager"/> 中已打开的文档（覆盖磁盘版本，支持未保存内容）。
///
/// 没有配置根目录时退化为“仅已打开文档”，因此单元测试可以只构造
/// <c>new WorkspaceIndex(documentManager)</c> 而不触碰文件系统。
/// </summary>
public sealed class WorkspaceIndex(DocumentManager documentManager) : IDisposable
{
    private readonly DocumentManager _documentManager = documentManager;
    private readonly WorkspaceDiskIndex _diskIndex = new();
    private readonly InstalledPackageIndex _packageIndex = new();

    /// <summary>当前索引根目录（文件系统绝对路径）</summary>
    public IReadOnlyList<string> Roots => _diskIndex.GetRoots();

    /// <summary>设置索引根目录；会清空磁盘缓存并在下次访问时重建</summary>
    public void SetRoots(IEnumerable<string>? roots)
    {
        _packageIndex.Clear();
        _diskIndex.SetRoots(roots);
    }

    /// <summary>强制下次访问时重新扫描磁盘文件</summary>
    public void Invalidate()
    {
        _diskIndex.Invalidate();
        _packageIndex.Clear();
    }

    /// <summary>设置磁盘文件索引预算（至少 1 个文件）</summary>
    public void SetFileBudget(int budget)
    {
        if (budget < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(budget), "索引预算必须大于 0");
        }

        _diskIndex.SetFileBudget(budget);
    }

    /// <summary>
    /// 预算用尽后继续扩大索引范围，返回最新状态。
    /// </summary>
    public WorkspaceIndexStatus ContinueIndexing(int additionalFiles = 500)
    {
        if (additionalFiles < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(additionalFiles), "追加数量必须大于 0");
        }

        _diskIndex.AddFileBudget(additionalFiles);
        return GetStatus();
    }

    /// <summary>清空缓存并重建索引，返回最新状态。</summary>
    public WorkspaceIndexStatus RebuildIndex()
    {
        _diskIndex.Rebuild();
        return GetStatus();
    }

    /// <summary>获取当前索引状态（会先按需刷新磁盘索引）</summary>
    public WorkspaceIndexStatus GetStatus()
    {
        var files = GetFiles();
        var installedPackageCount = GetInstalledPackages(null).Count;
        var snapshot = _diskIndex.GetStatusSnapshot();
        return new WorkspaceIndexStatus
        {
            Roots = snapshot.Roots,
            FileBudget = snapshot.FileBudget,
            DiskFileCount = snapshot.DiskFileCount,
            OpenDocumentCount = files.Count(file => file.IsOpen),
            IndexedFileCount = files.Count,
            BrokenFileCount = files.Count(file => file.HasError),
            InstalledPackageCount = installedPackageCount,
            IsTruncated = snapshot.IsTruncated,
            HasScanErrors = snapshot.HasScanErrors,
            LastScanUtc = snapshot.LastScanUtc
        };
    }

    /// <summary>
    /// 检查当前工作区索引是否完整到足以进行跨文件改写。
    /// 未配置根目录、扫描被截断、扫描/读取失败或存在无法解析的文件都会返回 false 与原因。
    /// </summary>
    public bool TryGetIndexCompleteness(out string? reason)
    {
        var files = GetFiles();
        if (!_diskIndex.TryValidateCompleteness(out reason))
        {
            return false;
        }

        var broken = files.FirstOrDefault(file => file.HasError);
        if (broken != null)
        {
            reason = $"索引中的文件无法完整解析：{broken.Uri}，无法确认引用是否完整。";
            return false;
        }

        return true;
    }

    /// <summary>获取当前索引快照（磁盘文件 + 已打开文档覆盖）</summary>
    public IReadOnlyList<IndexedFile> GetFiles()
    {
        var diskFiles = _diskIndex.GetFiles();
        var openDocuments = _documentManager.GetAllDocuments().ToList();

        var files = new Dictionary<string, IndexedFile>(StringComparer.Ordinal);
        foreach (var file in diskFiles)
        {
            files[file.Uri] = file;
        }

        // 已打开文档优先，保证未保存内容立即生效
        foreach (var (uri, document) in openDocuments)
        {
            files[uri] = WorkspaceIndexFileFactory.FromOpenDocument(uri, document);
        }

        return [.. files.Values];
    }

    /// <summary>
    /// 获取当前文件可见的已安装包入口模块（项目 packages/ 优先于全局 packages/）。
    /// </summary>
    public IReadOnlyList<InstalledPackageModule> GetInstalledPackages(string? currentFilePath)
    {
        var roots = Roots;
        var packageRoots = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddRoot(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                return;
            }

            try
            {
                var full = Path.GetFullPath(candidate);
                if (Directory.Exists(full) && seen.Add(full))
                {
                    packageRoots.Add(full);
                }
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 忽略非法路径
            }
        }

        var scopedToProject = false;
        if (!string.IsNullOrWhiteSpace(currentFilePath))
        {
            var context = ProjectContextResolver.Resolve(currentFilePath, roots);
            if (!string.IsNullOrEmpty(context.RootDirectory))
            {
                // 当前文件属于具体项目时只使用该项目的 packages，避免多根工作区跨项目泄漏包导出。
                scopedToProject = true;
                AddRoot(Path.Combine(context.RootDirectory, "packages"));
            }

            var directory = Path.GetDirectoryName(currentFilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                AddRoot(Path.Combine(directory, "packages"));
            }
        }

        if (!scopedToProject)
        {
            foreach (var root in roots)
            {
                AddRoot(Path.Combine(root, "packages"));
            }
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home))
        {
            AddRoot(Path.Combine(home, ".old8lang", "packages"));
        }

        return _packageIndex.GetModules(packageRoots);
    }

    /// <summary>
    /// 在所有已索引文件中解析符号。优先返回 <paramref name="preferredUri"/> 中声明的符号，
    /// 其次是第一个声明的符号。
    /// </summary>
    public bool TryResolveSymbol(
        string name,
        string? preferredUri,
        [NotNullWhen(true)] out SymbolInfo? symbol,
        [NotNullWhen(true)] out IndexedFile? file)
    {
        symbol = null;
        file = null;

        var files = GetFiles();
        var roots = Roots;
        string? projectKey = null;
        var allowGlobalUniqueFallback = false;

        if (preferredUri != null)
        {
            var preferred = files.FirstOrDefault(f => f.Uri == preferredUri);
            if (preferred != null)
            {
                projectKey = ProjectContextResolver.Resolve(preferred.FilePath, roots).Key;
                if (!string.IsNullOrEmpty(preferred.FilePath))
                {
                    var insideRoot = roots.Any(root => ProjectContextResolver.IsPathWithin(preferred.FilePath!, root));
                    allowGlobalUniqueFallback = !insideRoot;
                }

                if (preferred.TryGetSymbol(name, out var preferredSymbol))
                {
                    symbol = preferredSymbol;
                    file = preferred;
                    return true;
                }
            }
        }

        var fallbackCandidates = new List<(IndexedFile File, SymbolInfo Symbol)>();
        foreach (var candidate in files)
        {
            // 有明确项目归属时只在同一项目内回退，避免不同项目的同名声明互相污染
            if (!string.IsNullOrEmpty(projectKey) &&
                !string.Equals(
                    ProjectContextResolver.Resolve(candidate.FilePath, roots).Key,
                    projectKey,
                    StringComparison.OrdinalIgnoreCase))
            {
                if (allowGlobalUniqueFallback && candidate.TryGetSymbol(name, out var fallbackSymbol) &&
                    fallbackSymbol != null)
                {
                    fallbackCandidates.Add((candidate, fallbackSymbol));
                }

                continue;
            }

            if (candidate.TryGetSymbol(name, out var candidateSymbol))
            {
                symbol = candidateSymbol;
                file = candidate;
                return true;
            }
        }

        if (fallbackCandidates.Count == 1)
        {
            symbol = fallbackCandidates[0].Symbol;
            file = fallbackCandidates[0].File;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 跨文件查找顶层符号的引用（含定义）。
    /// </summary>
    /// <remarks>
    /// 为避免把互不相关的脚本中同名符号算进来，其他文件若自身声明了同名顶层符号，
    /// 则整个文件被跳过（该文件里的同名标识符属于它自己的定义）。
    /// </remarks>
    public List<SourceLocation> FindReferences(string symbolName, string? definitionUri = null)
    {
        var references = new List<SourceLocation>();
        var files = GetFiles();

        // 定义文件优先，保证定义位置排在前面
        var ordered = files
            .OrderByDescending(f => definitionUri != null && f.Uri == definitionUri)
            .ToList();

        foreach (var file in ordered)
        {
            var isDefinitionFile = definitionUri != null && file.Uri == definitionUri;
            if (!isDefinitionFile && file.DeclaresGlobal(symbolName))
            {
                continue;
            }

            WorkspaceIndexFileFactory.CollectIdentifierOccurrences(file, symbolName, references);
        }

        return references;
    }

    /// <summary>统计顶层符号的引用数量（含定义）</summary>
    public int CountReferences(string symbolName, string? definitionUri = null)
    {
        return FindReferences(symbolName, definitionUri).Count;
    }

    public void Dispose() => _diskIndex.Dispose();

    /// <summary>收集单文件内的标识符出现位置（不做跨文件歧义过滤）。</summary>
    public static List<SourceLocation> CollectIdentifierOccurrences(
        IndexedFile file,
        string symbolName,
        List<SourceLocation>? into = null,
        bool includeMemberAccess = false) =>
        WorkspaceIndexFileFactory.CollectIdentifierOccurrences(file, symbolName, into, includeMemberAccess);

    /// <summary>计算跨文件重命名的编辑位置。仅对顶层符号（函数/类/全局变量）跨文件生效。</summary>
    public Dictionary<string, List<SourceLocation>> FindRenameLocations(string symbolName, string? definitionUri)
    {
        var grouped = new Dictionary<string, List<SourceLocation>>(StringComparer.Ordinal);
        foreach (var location in FindReferences(symbolName, definitionUri))
        {
            if (!grouped.TryGetValue(location.Uri, out var list))
            {
                list = [];
                grouped[location.Uri] = list;
            }
            list.Add(location);
        }
        return grouped;
    }

    /// <summary>单文件内的重命名位置（方法/参数等文件内作用域符号）</summary>
    public static List<SourceLocation> FindLocalOccurrences(IndexedFile file, string symbolName) =>
        WorkspaceIndexFileFactory.FindLocalOccurrences(file, symbolName);

    /// <summary>按需解析一个尚未进入索引的磁盘文件；解析失败或文件不存在时返回 null。</summary>
    internal static IndexedFile? TryParseFile(string path) =>
        WorkspaceIndexFileFactory.TryParseFile(path);
}

