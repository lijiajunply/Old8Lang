using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol;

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
    private static readonly string[] SkippedDirectoryNames =
    [
        "bin", "obj", "node_modules", ".git", ".vs", ".vscode", ".idea", "out", "dist"
    ];

    private static readonly TimeSpan RescanInterval = TimeSpan.FromSeconds(2);
    private const int MaxIndexedFiles = 1000;

    private readonly DocumentManager _documentManager = documentManager;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, IndexedFile> _diskFiles = new(StringComparer.Ordinal);
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly InstalledPackageIndex _packageIndex = new();
    private string[] _roots = [];
    private DateTime _lastScanUtc = DateTime.MinValue;
    private bool _diskScanTruncated;
    private bool _diskScanHadErrors;
    private int _fileBudget = MaxIndexedFiles;
    private long _generation;
    private bool _disposed;

    /// <summary>当前索引根目录（文件系统绝对路径）</summary>
    public IReadOnlyList<string> Roots
    {
        get
        {
            lock (_gate)
            {
                return _roots;
            }
        }
    }

    /// <summary>设置索引根目录；会清空磁盘缓存并在下次访问时重建</summary>
    public void SetRoots(IEnumerable<string>? roots)
    {
        var normalized = (roots ?? [])
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path =>
            {
                try
                {
                    return Path.GetFullPath(path);
                }
                catch
                {
                    return path;
                }
            })
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        List<FileSystemWatcher> oldWatchers;
        lock (_gate)
        {
            oldWatchers = _watchers.ToList();
            _watchers.Clear();
            _roots = normalized;
            _diskFiles.Clear();
            _lastScanUtc = DateTime.MinValue;
            _diskScanTruncated = false;
            _diskScanHadErrors = false;
            _generation++;
            _packageIndex.Clear();
        }

        DisposeWatchers(oldWatchers);
        CreateWatchers(normalized);
    }

    /// <summary>强制下次访问时重新扫描磁盘文件</summary>
    public void Invalidate()
    {
        lock (_gate)
        {
            _diskFiles.Clear();
            _lastScanUtc = DateTime.MinValue;
            _diskScanTruncated = false;
            _diskScanHadErrors = false;
            _generation++;
            _packageIndex.Clear();
        }
    }

    /// <summary>设置磁盘文件索引预算（至少 1 个文件）</summary>
    public void SetFileBudget(int budget)
    {
        if (budget < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(budget), "索引预算必须大于 0");
        }

        lock (_gate)
        {
            _fileBudget = budget;
            _lastScanUtc = DateTime.MinValue;
            _generation++;
        }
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

        lock (_gate)
        {
            _fileBudget = _fileBudget > int.MaxValue - additionalFiles
                ? int.MaxValue
                : _fileBudget + additionalFiles;
            _lastScanUtc = DateTime.MinValue;
            _generation++;
        }

        return GetStatus();
    }

    /// <summary>清空缓存并重建索引，返回最新状态。</summary>
    public WorkspaceIndexStatus RebuildIndex()
    {
        lock (_gate)
        {
            _diskFiles.Clear();
            _lastScanUtc = DateTime.MinValue;
            _diskScanTruncated = false;
            _diskScanHadErrors = false;
            _generation++;
        }

        return GetStatus();
    }

    /// <summary>获取当前索引状态（会先按需刷新磁盘索引）</summary>
    public WorkspaceIndexStatus GetStatus()
    {
        var files = GetFiles();
        var installedPackageCount = GetInstalledPackages(null).Count;

        lock (_gate)
        {
            return new WorkspaceIndexStatus
            {
                Roots = _roots.ToList(),
                FileBudget = _fileBudget,
                DiskFileCount = _diskFiles.Count,
                OpenDocumentCount = files.Count(file => file.IsOpen),
                IndexedFileCount = files.Count,
                BrokenFileCount = files.Count(file => file.HasError),
                InstalledPackageCount = installedPackageCount,
                IsTruncated = _diskScanTruncated,
                HasScanErrors = _diskScanHadErrors,
                LastScanUtc = _lastScanUtc
            };
        }
    }

    /// <summary>
    /// 检查当前工作区索引是否完整到足以进行跨文件改写。
    /// 未配置根目录、扫描被截断、扫描/读取失败或存在无法解析的文件都会返回 false 与原因。
    /// </summary>
    public bool TryGetIndexCompleteness(out string? reason)
    {
        var files = GetFiles();

        lock (_gate)
        {
            if (_roots.Length == 0)
            {
                reason = "未配置工作区根目录，无法确认相关文件是否已全部索引。";
                return false;
            }

            if (_diskScanTruncated)
            {
                reason = $"工作区文件数量超过索引上限 {_fileBudget}，索引不完整，无法安全跨文件改写。";
                return false;
            }

            if (_diskScanHadErrors)
            {
                reason = "工作区扫描或读取存在错误，索引不完整，无法安全跨文件改写。";
                return false;
            }
        }

        var broken = files.FirstOrDefault(file => file.HasError);
        if (broken != null)
        {
            reason = $"索引中的文件无法完整解析：{broken.Uri}，无法确认引用是否完整。";
            return false;
        }

        reason = null;
        return true;
    }

    /// <summary>获取当前索引快照（磁盘文件 + 已打开文档覆盖）</summary>
    public IReadOnlyList<IndexedFile> GetFiles()
    {
        MaybeRefreshDiskFiles();

        // 注意：解析暂存文档可能间接触发语义分析并回查索引，因此不要在持锁状态下调用 GetAllDocuments
        var openDocuments = _documentManager.GetAllDocuments().ToList();

        var files = new Dictionary<string, IndexedFile>(StringComparer.Ordinal);
        lock (_gate)
        {
            // 统一以 LSP URI 为键（磁盘缓存内部用文件路径作键）
            foreach (var file in _diskFiles.Values)
            {
                files[file.Uri] = file;
            }
        }

        // 已打开文档优先，保证未保存内容立即生效
        foreach (var (uri, document) in openDocuments)
        {
            files[uri] = FromOpenDocument(uri, document);
        }

        return files.Values.ToList();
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
                var full = Path.GetFullPath(candidate!);
                if (Directory.Exists(full) && seen.Add(full))
                {
                    packageRoots.Add(full);
                }
            }
            catch
            {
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

            CollectIdentifierOccurrences(file, symbolName, references);
        }

        return references;
    }

    /// <summary>统计顶层符号的引用数量（含定义）</summary>
    public int CountReferences(string symbolName, string? definitionUri = null)
    {
        return FindReferences(symbolName, definitionUri).Count;
    }

    /// <summary>
    /// 收集单文件内的标识符出现位置（不做跨文件歧义过滤）。
    /// 用于方法、参数、属性等文件内作用域的符号。
    /// </summary>
    public static List<SourceLocation> CollectIdentifierOccurrences(
        IndexedFile file,
        string symbolName,
        List<SourceLocation>? into = null,
        bool includeMemberAccess = false)
    {
        var result = into ?? [];

        for (var i = 0; i < file.Tokens.Count; i++)
        {
            var token = file.Tokens[i];
            if (token.Type != LangTokenType.Identifier || token.Value != symbolName)
            {
                continue;
            }

            if (!IsReferenceLikeToken(file.Tokens, i, includeMemberAccess))
            {
                continue;
            }

            result.Add(new SourceLocation
            {
                Uri = file.Uri,
                Line = token.Line - 1,
                Column = token.Column,
                EndLine = token.Line - 1,
                EndColumn = token.Column + token.Value.Length
            });
        }

        return result;
    }

    /// <summary>
    /// 计算跨文件重命名的编辑位置。仅对顶层符号（函数/类/全局变量）跨文件生效。
    /// </summary>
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
    public static List<SourceLocation> FindLocalOccurrences(IndexedFile file, string symbolName)
    {
        return CollectIdentifierOccurrences(file, symbolName);
    }

    private sealed class DiskScanResult
    {
        public required Dictionary<string, IndexedFile> Files { get; init; }
        public bool Truncated { get; init; }
        public bool HadErrors { get; init; }
    }

    /// <summary>
    /// 按需在锁外完成磁盘发现与解析，再按代次发布结果，避免占用索引锁。
    /// </summary>
    private void MaybeRefreshDiskFiles()
    {
        string[] roots;
        int budget;
        long generation;
        Dictionary<string, IndexedFile> cached;

        lock (_gate)
        {
            if (_disposed || _roots.Length == 0)
            {
                return;
            }

            var now = DateTime.UtcNow;
            if (_lastScanUtc != DateTime.MinValue && now - _lastScanUtc < RescanInterval)
            {
                return;
            }

            roots = _roots;
            budget = _fileBudget;
            generation = _generation;
            cached = new Dictionary<string, IndexedFile>(_diskFiles, StringComparer.Ordinal);
        }

        var scan = ScanDiskFiles(roots, budget, cached);

        lock (_gate)
        {
            if (_disposed || _generation != generation)
            {
                return;
            }

            _lastScanUtc = DateTime.UtcNow;
            _diskScanTruncated = scan.Truncated;
            _diskScanHadErrors = scan.HadErrors;

            if (scan.Truncated || scan.HadErrors)
            {
                // 扫描不完整时保留未在本轮见到的缓存条目，等待补齐
                foreach (var (key, file) in scan.Files)
                {
                    _diskFiles[key] = file;
                }
            }
            else
            {
                _diskFiles.Clear();
                foreach (var (key, file) in scan.Files)
                {
                    _diskFiles[key] = file;
                }
            }
        }
    }

    private static DiskScanResult ScanDiskFiles(
        string[] roots,
        int budget,
        Dictionary<string, IndexedFile> cached)
    {
        var result = new Dictionary<string, IndexedFile>(StringComparer.Ordinal);
        var truncated = false;
        var hadErrors = false;
        var remaining = budget;
        var paths = new List<string>();

        foreach (var root in roots)
        {
            if (truncated)
            {
                break;
            }

            CollectSourceFiles(root, paths, ref remaining, ref truncated, ref hadErrors);
        }

        foreach (var path in paths)
        {
            string fullPath;
            FileInfo info;
            try
            {
                info = new FileInfo(path);
                fullPath = info.FullName;
            }
            catch
            {
                hadErrors = true;
                continue;
            }

            if (cached.TryGetValue(fullPath, out var cachedFile) &&
                cachedFile is { FilePath: not null } &&
                cachedFile.LastWriteUtc == info.LastWriteTimeUtc &&
                cachedFile.Length == info.Length)
            {
                result[fullPath] = cachedFile;
                continue;
            }

            IndexedFile parsed;
            try
            {
                parsed = BuildIndexedFile(
                    DocumentUri.FromFileSystemPath(path).ToString(),
                    path,
                    File.ReadAllText(path),
                    info.LastWriteTimeUtc,
                    info.Length);
            }
            catch
            {
                hadErrors = true;
                continue;
            }

            result[fullPath] = parsed;
        }

        return new DiskScanResult
        {
            Files = result,
            Truncated = truncated,
            HadErrors = hadErrors
        };
    }

    private static void CollectSourceFiles(
        string root,
        List<string> files,
        ref int remaining,
        ref bool truncated,
        ref bool hadErrors)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var directory = pending.Pop();

            string[] subdirectories;
            string[] directoryFiles;
            try
            {
                subdirectories = Directory.GetDirectories(directory);
                directoryFiles = Directory.GetFiles(directory, "*.old8");
            }
            catch
            {
                hadErrors = true;
                continue;
            }

            foreach (var file in directoryFiles)
            {
                if (remaining <= 0)
                {
                    truncated = true;
                    return;
                }

                remaining--;
                files.Add(file);
            }

            foreach (var subdirectory in subdirectories)
            {
                var name = Path.GetFileName(subdirectory);
                if (SkippedDirectoryNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                pending.Push(subdirectory);
            }
        }
    }

    private void CreateWatchers(IReadOnlyList<string> roots)
    {
        foreach (var root in roots)
        {
            try
            {
                var watcher = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    Filter = "*",
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                watcher.Created += OnWatchedChange;
                watcher.Changed += OnWatchedChange;
                watcher.Deleted += OnWatchedChange;
                watcher.Renamed += OnWatchedRename;
                watcher.Error += OnWatchedError;
                watcher.EnableRaisingEvents = true;

                lock (_gate)
                {
                    if (_disposed)
                    {
                        watcher.Dispose();
                    }
                    else
                    {
                        _watchers.Add(watcher);
                    }
                }
            }
            catch
            {
                // 无法监听时仍由按需补充扫描兜底
            }
        }
    }

    private void OnWatchedChange(object sender, FileSystemEventArgs e) => MarkDiskDirty();

    private void OnWatchedRename(object sender, RenamedEventArgs e) => MarkDiskDirty();

    private void OnWatchedError(object sender, ErrorEventArgs e) => MarkDiskDirty();

    private void MarkDiskDirty()
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _lastScanUtc = DateTime.MinValue;
            }
        }
    }

    private static void DisposeWatchers(IEnumerable<FileSystemWatcher> watchers)
    {
        foreach (var watcher in watchers)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            catch
            {
                // 忽略释放失败
            }
        }
    }

    public void Dispose()
    {
        List<FileSystemWatcher> watchers;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            watchers = _watchers.ToList();
            _watchers.Clear();
        }

        DisposeWatchers(watchers);
    }

    private static IndexedFile BuildIndexedFile(
        string uri,
        string? filePath,
        string text,
        DateTime lastWriteUtc = default,
        long length = 0)
    {
        List<LangToken> tokens = [];
        Dictionary<string, SymbolInfo> symbols = new();
        SymbolScope? rootScope = null;
        List<CallSite> topLevelCalls = [];
        BlockStatement? ast = null;
        List<ModuleImportInfo> imports = [];
        var parsed = false;
        var hasError = false;

        try
        {
            tokens = LangTokenizer.Tokenize(text);
        }
        catch
        {
            // 词法分析失败时仍保留文件条目（没有 token），不影响其他文件
            hasError = !string.IsNullOrWhiteSpace(text);
        }

        if (tokens.Count > 0)
        {
            try
            {
                var parser = new LangParser.LangParser(tokens, text, uri);
                ast = parser.ParseProgram();
                var builder = new SymbolTableBuilder(uri, tokens);
                rootScope = builder.BuildWithScope(ast);
                symbols = rootScope.Symbols;
                topLevelCalls = builder.TopLevelCalls;
                imports = ModuleImportExtractor.Extract(ast, tokens, uri);
                parsed = true;
            }
            catch
            {
                // 语法错误文件不提供符号，但 token 仍可用于文本级引用
                hasError = true;
            }
        }

        return new IndexedFile
        {
            Uri = uri,
            FilePath = filePath,
            Text = text,
            Tokens = tokens,
            Symbols = symbols,
            RootScope = rootScope,
            TopLevelCalls = topLevelCalls,
            Ast = ast,
            Imports = imports,
            Parsed = parsed,
            HasError = hasError,
            LastWriteUtc = lastWriteUtc,
            Length = length
        };
    }

    /// <summary>
    /// 按需解析一个尚未进入索引的磁盘文件（例如被工作区外路径导入的模块）。
    /// 解析失败或文件不存在时返回 null。
    /// </summary>
    internal static IndexedFile? TryParseFile(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return null;
            }

            var info = new FileInfo(path);
            var text = File.ReadAllText(path);
            return BuildIndexedFile(
                DocumentUri.FromFileSystemPath(path).ToString(),
                path,
                text,
                info.LastWriteTimeUtc,
                info.Length);
        }
        catch
        {
            return null;
        }
    }

    private static IndexedFile FromOpenDocument(string uri, DocumentParseResult? document)
    {
        if (document == null)
        {
            return new IndexedFile
            {
                Uri = uri,
                Text = string.Empty,
                Tokens = [],
                Symbols = new Dictionary<string, SymbolInfo>(),
                IsOpen = true
            };
        }

        return new IndexedFile
        {
            Uri = uri,
            FilePath = TryGetFilePath(uri),
            Text = document.Text,
            Tokens = document.Tokens ?? [],
            Symbols = document.SymbolTable ?? new Dictionary<string, SymbolInfo>(),
            RootScope = document.RootScope,
            TopLevelCalls = document.TopLevelCalls,
            Ast = document.Ast,
            Imports = ModuleImportExtractor.Extract(document.Ast, document.Tokens ?? [], uri),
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
                return DocumentUri.From(uri).GetFileSystemPath();
            }
        }
        catch
        {
            // 非文件 URI（例如 untitled 文档）没有文件路径
        }

        return null;
    }

    /// <summary>
    /// 判断某个标识符 token 是否应算作“引用”。
    /// 排除成员访问（<c>obj.name</c> 中的 <c>name</c>）和参数声明，避免跨文件误报。
    /// </summary>
    private static bool IsReferenceLikeToken(List<LangToken> tokens, int index, bool includeMemberAccess)
    {
        if (!includeMemberAccess && index > 0 &&
            tokens[index - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot)
        {
            return false;
        }

        // 参数声明：func f(a: int) / (a: int, b: int)
        if (index + 1 < tokens.Count && tokens[index + 1].Type == LangTokenType.Colon)
        {
            if (index == 0)
            {
                return false;
            }

            var previous = tokens[index - 1].Type;
            if (previous is LangTokenType.LeftParen or LangTokenType.Comma or LangTokenType.Func)
            {
                return false;
            }
        }

        return true;
    }
}
