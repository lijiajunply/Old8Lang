using System.Text.Json;

namespace Old8Lang.LanguageServer.Services;

/// <summary>一个已安装包的入口模块及其顶层导出符号。</summary>
public sealed record InstalledPackageModule(
    string PackageName,
    string Version,
    string PackageDirectory,
    string EntryPath,
    IndexedFile EntryFile,
    IReadOnlyDictionary<string, Models.SymbolInfo> Exports);

/// <summary>
/// 已安装依赖包的 static 索引：扫描项目/工作区 packages/ 与全局 ~/.old8lang/packages，
/// 解析包入口的顶层导出；按包目录清单与入口文件元数据缓存，包升级/替换后自动失效。
/// </summary>
public sealed class InstalledPackageIndex
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string[]> _directoryCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (DateTime Mtime, long Length)> _directoryStamp = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CachedPackage> _packages = new(StringComparer.Ordinal);

    private sealed record CachedPackage(
        DateTime ManifestMtimeUtc,
        long ManifestLength,
        string? ManifestPath,
        string EntryPath,
        DateTime EntryMtimeUtc,
        long EntryLength,
        InstalledPackageModule Module);

    public void Clear()
    {
        lock (_gate)
        {
            _directoryCache.Clear();
            _directoryStamp.Clear();
            _packages.Clear();
        }
    }

    public IReadOnlyList<InstalledPackageModule> GetModules(IEnumerable<string> packageRoots)
    {
        var result = new List<InstalledPackageModule>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var packageRoot in packageRoots)
        {
            if (string.IsNullOrWhiteSpace(packageRoot) || !Directory.Exists(packageRoot))
            {
                continue;
            }

            string[] directories;
            try
            {
                var info = new DirectoryInfo(packageRoot);
                var stamp = (info.LastWriteTimeUtc, 0L);
                lock (_gate)
                {
                    if (_directoryCache.TryGetValue(packageRoot, out var cachedDirectories) &&
                        cachedDirectories != null &&
                        _directoryStamp.TryGetValue(packageRoot, out var oldStamp) &&
                        oldStamp == stamp)
                    {
                        directories = cachedDirectories;
                    }
                    else
                    {
                        directories = Directory.GetDirectories(packageRoot);
                        _directoryCache[packageRoot] = directories;
                        _directoryStamp[packageRoot] = stamp;
                    }
                }
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                continue;
            }

            var groups = directories
                .Select(directory =>
                {
                    var name = Path.GetFileName(directory) ?? string.Empty;
                    var at = name.IndexOf('@');
                    var packageName = at > 0 ? name[..at] : name;
                    var version = at > 0 ? name[(at + 1)..] : "";
                    return (Directory: directory, Name: packageName, Version: version, Exact: at <= 0);
                })
                .Where(group => !string.IsNullOrWhiteSpace(group.Name))
                .GroupBy(group => group.Name, StringComparer.OrdinalIgnoreCase);

            foreach (var group in groups)
            {
                if (seenNames.Contains(group.Key))
                {
                    continue;
                }

                var chosen = group
                    .OrderByDescending(item => item.Exact)
                    .ThenByDescending(item => ParseVersion(item.Version))
                    .ThenBy(item => item.Directory, StringComparer.Ordinal)
                    .First();

                var module = LoadPackage(chosen.Directory, group.Key, chosen.Version);
                if (module is not null)
                {
                    seenNames.Add(group.Key);
                    result.Add(module);
                }
            }
        }

        return result;
    }

    private static Version ParseVersion(string versionText)
    {
        var normalized = versionText.TrimStart('v', 'V');
        return Version.TryParse(normalized, out var version) ? version : new Version(0, 0);
    }

    private InstalledPackageModule? LoadPackage(string packageDirectory, string packageName, string directoryVersion)
    {
        string? manifestPath = null;
        DateTime manifestMtime = default;
        long manifestLength = 0;
        string? main = null;
        string version = directoryVersion;

        try
        {
            var manifestCandidate = Path.Combine(packageDirectory, "o8package.json");
            if (File.Exists(manifestCandidate))
            {
                var manifestInfo = new FileInfo(manifestCandidate);
                manifestPath = manifestCandidate;
                manifestMtime = manifestInfo.LastWriteTimeUtc;
                manifestLength = manifestInfo.Length;

                // 清单很小，读取后用于定位 main/version；入口缓存仍按文件元数据失效
                using var document = JsonDocument.Parse(File.ReadAllText(manifestCandidate));
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (document.RootElement.TryGetProperty("main", out var mainElement) &&
                        mainElement.ValueKind == JsonValueKind.String)
                    {
                        main = mainElement.GetString();
                    }

                    if (document.RootElement.TryGetProperty("version", out var versionElement) &&
                        versionElement.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrWhiteSpace(versionElement.GetString()))
                    {
                        version = versionElement.GetString()!;
                    }
                }
            }
        }
        catch (Exception caughtException) when (caughtException is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            // 清单损坏时仍尝试默认入口
        }

        var entryPath = FindEntryPath(packageDirectory, packageName, main);
        if (entryPath is null)
        {
            return null;
        }

        FileInfo entryInfo;
        try
        {
            entryInfo = new FileInfo(entryPath);
            if (!entryInfo.Exists)
            {
                return null;
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            return null;
        }

        lock (_gate)
        {
            if (_packages.TryGetValue(packageDirectory, out var cached) &&
                cached.ManifestPath == manifestPath &&
                cached.ManifestMtimeUtc == manifestMtime &&
                cached.ManifestLength == manifestLength &&
                cached.EntryPath == entryPath &&
                cached.EntryMtimeUtc == entryInfo.LastWriteTimeUtc &&
                cached.EntryLength == entryInfo.Length)
            {
                return cached.Module;
            }
        }

        var indexed = WorkspaceIndex.TryParseFile(entryPath);
        if (indexed is null)
        {
            return null;
        }

        var module = new InstalledPackageModule(
            packageName,
            version,
            packageDirectory,
            entryPath,
            indexed,
            indexed.Symbols);

        lock (_gate)
        {
            _packages[packageDirectory] = new CachedPackage(
                manifestMtime,
                manifestLength,
                manifestPath,
                entryPath,
                entryInfo.LastWriteTimeUtc,
                entryInfo.Length,
                module);
        }

        return module;
    }

    private static string? FindEntryPath(string packageDirectory, string packageName, string? main)
    {
        try
        {
            var fullPackageRoot = Path.GetFullPath(packageDirectory);
            if (!string.IsNullOrWhiteSpace(main))
            {
                var mainCandidate = Path.GetFullPath(Path.Combine(packageDirectory, main));
                if ((mainCandidate.StartsWith(fullPackageRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                     mainCandidate.Equals(fullPackageRoot, StringComparison.OrdinalIgnoreCase)) &&
                    File.Exists(mainCandidate))
                {
                    return mainCandidate;
                }
            }

            string[] candidates =
            [
                Path.Combine(packageDirectory, "index.old8"),
                Path.Combine(packageDirectory, $"{packageName}.old8"),
                Path.Combine(packageDirectory, "main.old8")
            ];
            return candidates.FirstOrDefault(File.Exists);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return null;
        }
    }
}
