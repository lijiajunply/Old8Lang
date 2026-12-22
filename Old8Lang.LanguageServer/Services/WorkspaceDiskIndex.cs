using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Old8Lang.LanguageServer.Services;

/// <summary>工作区磁盘索引状态：根目录、文件缓存、按需扫描、文件监听、预算与完整性校验。</summary>
internal sealed class WorkspaceDiskIndex : IDisposable
{
    private static readonly string[] SkippedDirectoryNames =
    [
        "bin", "obj", "node_modules", ".git", ".vs", ".vscode", ".idea", "out", "dist"
    ];

    private static readonly TimeSpan RescanInterval = TimeSpan.FromSeconds(2);
    private const int MaxIndexedFiles = 1000;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, IndexedFile> _diskFiles = new(StringComparer.Ordinal);
    private readonly List<FileSystemWatcher> _watchers = [];
    private string[] _roots = [];
    private DateTime _lastScanUtc = DateTime.MinValue;
    private bool _diskScanTruncated;
    private bool _diskScanHadErrors;
    private int _fileBudget = MaxIndexedFiles;
    private long _generation;
    private bool _disposed;

    public string[] GetRoots()
    {
        lock (_gate)
        {
            return [.. _roots];
        }
    }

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
                catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                    return path;
                }
            })
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        List<FileSystemWatcher> oldWatchers;
        lock (_gate)
        {
            oldWatchers = [.. _watchers];
            _watchers.Clear();
            _roots = normalized;
            _diskFiles.Clear();
            _lastScanUtc = DateTime.MinValue;
            _diskScanTruncated = false;
            _diskScanHadErrors = false;
            _generation++;
        }

        DisposeWatchers(oldWatchers);
        CreateWatchers(normalized);
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _diskFiles.Clear();
            _lastScanUtc = DateTime.MinValue;
            _diskScanTruncated = false;
            _diskScanHadErrors = false;
            _generation++;
        }
    }

    public void SetFileBudget(int budget)
    {
        lock (_gate)
        {
            _fileBudget = budget;
            _lastScanUtc = DateTime.MinValue;
            _generation++;
        }
    }

    public void AddFileBudget(int additionalFiles)
    {
        lock (_gate)
        {
            _fileBudget = _fileBudget > int.MaxValue - additionalFiles
                ? int.MaxValue
                : _fileBudget + additionalFiles;
            _lastScanUtc = DateTime.MinValue;
            _generation++;
        }
    }

    public void Rebuild()
    {
        lock (_gate)
        {
            _diskFiles.Clear();
            _lastScanUtc = DateTime.MinValue;
            _diskScanTruncated = false;
            _diskScanHadErrors = false;
            _generation++;
        }
    }

    public (string[] Roots, int FileBudget, int DiskFileCount, bool IsTruncated, bool HasScanErrors, DateTime LastScanUtc) GetStatusSnapshot()
    {
        lock (_gate)
        {
            return ([.. _roots], _fileBudget, _diskFiles.Count, _diskScanTruncated, _diskScanHadErrors, _lastScanUtc);
        }
    }

    public bool TryValidateCompleteness(out string? reason)
    {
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

        reason = null;
        return true;
    }

    public List<IndexedFile> GetFiles()
    {
        MaybeRefreshDiskFiles();
        lock (_gate)
        {
            return [.. _diskFiles.Values];
        }
    }

    private sealed class DiskScanResult
    {
        public required Dictionary<string, IndexedFile> Files { get; init; }
        public bool Truncated { get; init; }
        public bool HadErrors { get; init; }
    }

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

            if (!scan.Truncated && !scan.HadErrors)
            {
                _diskFiles.Clear();
            }

            foreach (var (key, file) in scan.Files)
            {
                _diskFiles[key] = file;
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
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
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
                parsed = WorkspaceIndexFileFactory.BuildIndexedFile(
                    DocumentUri.FromFileSystemPath(path).ToString(),
                    path,
                    File.ReadAllText(path),
                    info.LastWriteTimeUtc,
                    info.Length);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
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
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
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

    private static void DisposeWatchers(IEnumerable<FileSystemWatcher> watchers)
    {
        foreach (var watcher in watchers)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            catch (Exception caughtException) when (caughtException is ObjectDisposedException or AggregateException or InvalidOperationException or IOException or System.Net.Sockets.SocketException or OperationCanceledException) {
                // 忽略释放失败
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
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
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
}
