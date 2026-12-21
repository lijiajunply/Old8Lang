using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;
using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Old8Lang.LanguageServer.Services;

/// <summary>Partial implementation split from WorkspaceIndex.</summary>
public sealed partial class WorkspaceIndex
{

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
            watchers = [.. _watchers];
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
            (tokens, _) = StaticSemanticFrontend.Tokenize(text);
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
                ast = StaticSemanticFrontend.ParseOrThrow(tokens, [], text, uri, null).Ast!;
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
