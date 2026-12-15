using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Old8Lang.ProjectManagement;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Core.Workspace;

/// <summary>
/// 工作区管理服务：支持单文件、普通目录与含 <c>o8package.json</c> 的项目。
/// 绝不自动创建 <c>o8package.json</c>，普通目录绝不猜测唯一入口，本地状态保存在 <c>.old8ide/session.json</c>。
/// </summary>
public sealed class WorkspaceService : IDisposable
{
    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".idea", ".old8ide", "bin", "obj", "node_modules", "TestResults", "BenchmarkDotNet.Artifacts"
    };

    private static readonly JsonSerializerOptions SessionJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public const string DataRootEnvVar = "OLD8LANG_IDE_DATA_ROOT";

    private readonly string? _appDataRoot;
    private FileSystemWatcher? _watcher;

    public WorkspaceService(string? appDataRoot = null)
    {
        _appDataRoot = string.IsNullOrWhiteSpace(appDataRoot)
            ? Environment.GetEnvironmentVariable(DataRootEnvVar)
            : appDataRoot;
    }

    public WorkspaceState Current { get; private set; } = new();

    public event Action<string>? ExternalFileChanged;

    public WorkspaceState OpenSingleFile(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var dir = Path.GetDirectoryName(fullPath);
        StopWatcher();

        Current = new WorkspaceState
        {
            Kind = WorkspaceKind.SingleFile,
            RootDirectory = dir
        };
        return Current;
    }

    public WorkspaceState OpenFolderOrProject(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var rootDir = File.Exists(fullPath)
            ? Path.GetDirectoryName(fullPath)!
            : fullPath;

        var configPath = Path.Combine(rootDir, ProjectConfig.FileName);
        if (File.Exists(configPath))
        {
            try
            {
                var config = ProjectConfig.LoadFromFile(configPath);
                if (config is null)
                {
                    Current = new WorkspaceState
                    {
                        Kind = WorkspaceKind.Project,
                        RootDirectory = rootDir,
                        ConfigFilePath = configPath,
                        ConfigError = DescribeConfigError(configPath)
                    };
                }
                else
                {
                    Current = new WorkspaceState
                    {
                        Kind = WorkspaceKind.Project,
                        RootDirectory = rootDir,
                        ConfigFilePath = configPath,
                        ProjectConfig = config
                    };
                }
            }
            catch (Exception ex)
            {
                Current = new WorkspaceState
                {
                    Kind = WorkspaceKind.Project,
                    RootDirectory = rootDir,
                    ConfigFilePath = configPath,
                    ConfigError = $"加载 {ProjectConfig.FileName} 失败：{ex.Message}"
                };
            }
        }
        else
        {
            // 普通目录：不自动生成项目配置，不猜测唯一入口
            Current = new WorkspaceState
            {
                Kind = WorkspaceKind.Folder,
                RootDirectory = rootDir
            };
        }

        StartWatcher(rootDir);
        return Current;
    }

    /// <summary>
    /// 按文档路径解析所属项目：在所属工作区内向上查找最近的 <c>o8package.json</c>；
    /// 未找到时回退工作区根，独立文件使用文件目录。无效清单返回带定位的错误，不静默回退到父项目。
    /// </summary>
    public WorkspaceState ResolveDocumentContext(string? documentPath)
    {
        if (string.IsNullOrWhiteSpace(documentPath))
        {
            return Current;
        }

        var fullDocument = Path.GetFullPath(documentPath);
        var documentDirectory = File.Exists(fullDocument)
            ? Path.GetDirectoryName(fullDocument) ?? fullDocument
            : Path.GetDirectoryName(fullDocument) ?? Directory.GetCurrentDirectory();

        var workspaceRoot = Current.RootDirectory is { Length: > 0 } root
            ? Path.GetFullPath(root)
            : null;

        if (workspaceRoot is not null && IsPathWithin(documentDirectory, workspaceRoot))
        {
            var dir = new DirectoryInfo(documentDirectory);
            while (dir is not null)
            {
                var configPath = Path.Combine(dir.FullName, ProjectConfig.FileName);
                if (File.Exists(configPath))
                {
                    return LoadProjectState(dir.FullName, configPath);
                }

                if (PathsEqual(dir.FullName, workspaceRoot))
                {
                    break;
                }

                dir = dir.Parent;
            }

            return Current.Kind switch
            {
                WorkspaceKind.Project when Current.ConfigFilePath is not null &&
                    PathsEqual(Path.GetDirectoryName(Current.ConfigFilePath) ?? workspaceRoot, workspaceRoot) =>
                    Current,
                WorkspaceKind.SingleFile => new WorkspaceState
                {
                    Kind = WorkspaceKind.SingleFile,
                    RootDirectory = documentDirectory
                },
                _ => new WorkspaceState
                {
                    Kind = WorkspaceKind.Folder,
                    RootDirectory = workspaceRoot
                }
            };
        }

        // 文档不在当前工作区时，仅向上找到所属项目；没有清单则以文件目录作为独立上下文。
        var standaloneDir = new DirectoryInfo(documentDirectory);
        while (standaloneDir is not null)
        {
            var configPath = Path.Combine(standaloneDir.FullName, ProjectConfig.FileName);
            if (File.Exists(configPath))
            {
                return LoadProjectState(standaloneDir.FullName, configPath);
            }

            standaloneDir = standaloneDir.Parent;
        }

        return new WorkspaceState
        {
            Kind = WorkspaceKind.SingleFile,
            RootDirectory = documentDirectory
        };
    }

    private static WorkspaceState LoadProjectState(string projectRoot, string configPath)
    {
        try
        {
            var config = ProjectConfig.LoadFromFile(configPath);
            if (config is null)
            {
                return new WorkspaceState
                {
                    Kind = WorkspaceKind.Project,
                    RootDirectory = projectRoot,
                    ConfigFilePath = configPath,
                    ConfigError = DescribeConfigError(configPath)
                };
            }

            return new WorkspaceState
            {
                Kind = WorkspaceKind.Project,
                RootDirectory = projectRoot,
                ConfigFilePath = configPath,
                ProjectConfig = config
            };
        }
        catch (Exception ex)
        {
            return new WorkspaceState
            {
                Kind = WorkspaceKind.Project,
                RootDirectory = projectRoot,
                ConfigFilePath = configPath,
                ConfigError = $"加载 {ProjectConfig.FileName} 失败：{ex.Message}"
            };
        }
    }

    private static string DescribeConfigError(string configPath)
    {
        try
        {
            using var _ = JsonDocument.Parse(File.ReadAllText(configPath));
        }
        catch (JsonException ex)
        {
            var line = (ex.LineNumber ?? 0) + 1;
            var column = (ex.BytePositionInLine ?? 0) + 1;
            return $"无法解析项目配置文件：{configPath}（第 {line} 行第 {column} 列）：{ex.Message}";
        }
        catch (Exception ex)
        {
            return $"加载 {ProjectConfig.FileName} 失败：{ex.Message}";
        }

        return $"无法解析项目配置文件：{configPath}";
    }

    private static bool IsPathWithin(string path, string root)
    {
        if (PathsEqual(path, root)) return true;
        var normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return normalizedPath.StartsWith(normalizedRoot, comparison);
    }

    private static bool PathsEqual(string left, string right)
        => string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);

    /// <summary>
    /// 按设计契约解析有效执行模式：显式运行配置 > 所选环境 > 项目默认 > 单文件默认(Interpreter)。
    /// </summary>
    public ExecutionMode ResolveExecutionMode(RunConfiguration? config, WorkspaceState? context = null)
    {
        if (config?.ExplicitMode is { } explicitMode)
        {
            return explicitMode;
        }

        var project = (context ?? Current).ProjectConfig;
        if (project is not null)
        {
            if (!string.IsNullOrWhiteSpace(config?.EnvironmentName) &&
                project.Old8Lang.Environments.TryGetValue(config.EnvironmentName, out var envConfig) &&
                !string.IsNullOrWhiteSpace(envConfig.Runtime))
            {
                return ParseRuntimeName(envConfig.Runtime);
            }

            if (!string.IsNullOrWhiteSpace(project.Old8Lang.Runtime))
            {
                return ParseRuntimeName(project.Old8Lang.Runtime);
            }
        }

        return ExecutionMode.Interpreter;
    }

    /// <summary>
    /// 解析入口文件路径。普通目录不会猜测唯一入口；项目模式优先显式覆盖，其次 <c>o8package.json</c> 的 <c>main</c>。
    /// </summary>
    public (string? EntryPath, string? Error) ResolveEntryFile(
        RunConfiguration? config,
        string? activeDocumentPath,
        WorkspaceState? context = null)
    {
        var state = context ?? Current;
        if (!string.IsNullOrWhiteSpace(config?.EntryFilePath))
        {
            var resolved = ResolveRelativePath(config.EntryFilePath, state.RootDirectory);
            return File.Exists(resolved)
                ? (resolved, null)
                : (null, $"指定的入口文件不存在：{resolved}");
        }

        if (state.Kind == WorkspaceKind.Project && state.ProjectConfig is { } project)
        {
            if (!string.IsNullOrWhiteSpace(project.Main))
            {
                var mainPath = ResolveRelativePath(project.Main, state.RootDirectory);
                return File.Exists(mainPath)
                    ? (mainPath, null)
                    : (null, $"o8package.json 中配置的 main 入口不存在：{mainPath}");
            }

            if (!string.IsNullOrWhiteSpace(activeDocumentPath) && File.Exists(activeDocumentPath))
            {
                return (Path.GetFullPath(activeDocumentPath), null);
            }

            return (null, "项目配置未声明 main 入口，请在运行配置中选择入口文件或打开一个 .old8 文件。");
        }

        if (!string.IsNullOrWhiteSpace(activeDocumentPath) && File.Exists(activeDocumentPath))
        {
            return (Path.GetFullPath(activeDocumentPath), null);
        }

        return (null, "当前工作区没有指定入口文件，请打开或选择一个 .old8 文件。");
    }

    /// <summary>
    /// 合并环境变量（环境配置 + 运行配置显式变量）。
    /// </summary>
    public Dictionary<string, string> ResolveEnvironmentVariables(RunConfiguration? config, WorkspaceState? context = null)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var state = context ?? Current;
        if (state.ProjectConfig is { } project &&
            !string.IsNullOrWhiteSpace(config?.EnvironmentName) &&
            project.Old8Lang.Environments.TryGetValue(config.EnvironmentName, out var envConfig))
        {
            foreach (var (k, v) in envConfig.EnvironmentVariables)
            {
                result[k] = v;
            }
        }

        if (config is not null)
        {
            foreach (var (k, v) in config.ExtraEnvironmentVariables)
            {
                result[k] = v;
            }
        }

        return result;
    }

    public static ExecutionMode ParseRuntimeName(string? runtime)
    {
        return runtime?.Trim().ToLowerInvariant() switch
        {
            "vm" or "bytecode" => ExecutionMode.Vm,
            "il" or "compiler" or "compile" or "c" => ExecutionMode.Il,
            _ => ExecutionMode.Interpreter
        };
    }

    public IReadOnlyList<FileTreeNode> BuildFileTree(int maxDepth = 8)
    {
        if (string.IsNullOrWhiteSpace(Current.RootDirectory) || !Directory.Exists(Current.RootDirectory))
        {
            return [];
        }

        var root = new FileTreeNode
        {
            Name = Path.GetFileName(Current.RootDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
            FullPath = Current.RootDirectory,
            IsDirectory = true
        };
        PopulateDirectory(root, 0, maxDepth);
        return [root];
    }

    /// <summary>枚举工作区中的文件候选列表，供统一搜索使用。</summary>
    public IReadOnlyList<Ui.SearchFileCandidate> ListWorkspaceFiles(int maxFiles = 2000, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(Current.RootDirectory) || !Directory.Exists(Current.RootDirectory))
        {
            return [];
        }

        var root = Current.RootDirectory;
        var results = new List<Ui.SearchFileCandidate>();
        foreach (var file in EnumerateWorkspaceFiles(root))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (results.Count >= maxFiles) break;
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            results.Add(new Ui.SearchFileCandidate(file, rel, Path.GetFileName(file)));
        }

        return results;
    }

    public async Task<IReadOnlyList<TextSearchMatch>> SearchTextAsync(
        string query,
        bool caseSensitive = false,
        bool useRegex = false,
        int maxResults = 500,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query) ||
            string.IsNullOrWhiteSpace(Current.RootDirectory) ||
            !Directory.Exists(Current.RootDirectory))
        {
            return [];
        }

        Regex? regex = null;
        if (useRegex)
        {
            var options = RegexOptions.Compiled | (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
            regex = new Regex(query, options);
        }

        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var matches = new List<TextSearchMatch>();

        foreach (var file in EnumerateWorkspaceFiles(Current.RootDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (matches.Count >= maxResults)
            {
                break;
            }

            var ext = Path.GetExtension(file);
            if (!ext.Equals(".old8", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".ol", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".json", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".md", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string[] lines;
            try
            {
                lines = await File.ReadAllLinesAsync(file, cancellationToken);
            }
            catch
            {
                continue;
            }

            var rel = Path.GetRelativePath(Current.RootDirectory, file);
            for (int i = 0; i < lines.Length && matches.Count < maxResults; i++)
            {
                var line = lines[i];
                if (regex is not null)
                {
                    var m = regex.Match(line);
                    if (m.Success)
                    {
                        matches.Add(new TextSearchMatch(file, rel, i + 1, m.Index, line.Trim()));
                    }
                }
                else
                {
                    var idx = line.IndexOf(query, comparison);
                    if (idx >= 0)
                    {
                        matches.Add(new TextSearchMatch(file, rel, i + 1, idx, line.Trim()));
                    }
                }
            }
        }

        return matches;
    }

    /// <summary>
    /// 计算构建输入指纹（入口 + 工作区 .old8/.ol 源码 + 模式 + 预处理符号 + 环境名），用于检测产物过期。
    /// </summary>
    public string ComputeBuildFingerprint(
        string entryFilePath,
        ExecutionMode mode,
        IReadOnlyList<string> preprocessorSymbols,
        string? environmentName)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Feed(string s) => sha.AppendData(Encoding.UTF8.GetBytes(s));

        Feed($"mode={mode}\nenv={environmentName ?? ""}\nsymbols={string.Join(",", preprocessorSymbols.OrderBy(x => x, StringComparer.Ordinal))}\n");
        var fullEntry = Path.GetFullPath(entryFilePath);
        Feed($"entry={fullEntry}\n");

        var filesToHash = new SortedSet<string>(StringComparer.Ordinal);
        if (File.Exists(fullEntry))
        {
            filesToHash.Add(fullEntry);
        }

        var root = Current.RootDirectory ?? Path.GetDirectoryName(fullEntry);
        if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root))
        {
            foreach (var f in EnumerateWorkspaceFiles(root))
            {
                var ext = Path.GetExtension(f);
                if (ext.Equals(".old8", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".ol", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetFileName(f).Equals(ProjectConfig.FileName, StringComparison.OrdinalIgnoreCase))
                {
                    filesToHash.Add(Path.GetFullPath(f));
                }
            }
        }

        foreach (var f in filesToHash)
        {
            try
            {
                Feed($"file:{f}\n");
                sha.AppendData(File.ReadAllBytes(f));
                Feed("\n");
            }
            catch
            {
                Feed($"file:{f}:unreadable\n");
            }
        }

        return Convert.ToHexString(sha.GetHashAndReset())[..16];
    }

    public bool TryLoadSessionState(string? workspaceRoot, out IdeSessionState state)
    {
        state = new IdeSessionState();
        var path = GetSessionFilePath(workspaceRoot);
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            var loaded = JsonSerializer.Deserialize<IdeSessionState>(json, SessionJsonOptions);
            if (loaded is null)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(loaded.WorkspaceRoot) && !string.IsNullOrWhiteSpace(workspaceRoot))
            {
                loaded.WorkspaceRoot = Path.GetFullPath(workspaceRoot);
            }

            state = loaded;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public IdeSessionState LoadSessionState(string? workspaceRoot = null)
    {
        return TryLoadSessionState(workspaceRoot, out var state) ? state : new IdeSessionState();
    }

    /// <summary>启动时若全局会话指向有效工作区，则优先使用工作区自身的会话；工作区会话缺失或损坏时回退到全局会话。</summary>
    public IdeSessionState ResolveStartupSession(IdeSessionState globalSession)
    {
        if (string.IsNullOrWhiteSpace(globalSession.WorkspaceRoot) || !Directory.Exists(globalSession.WorkspaceRoot))
        {
            return globalSession;
        }

        if (!TryLoadSessionState(globalSession.WorkspaceRoot, out var workspaceSession))
        {
            return globalSession;
        }

        if (string.IsNullOrWhiteSpace(workspaceSession.WorkspaceRoot))
        {
            return globalSession;
        }

        return workspaceSession;
    }

    public void SaveSessionState(IdeSessionState state, string? workspaceRoot = null, bool mirrorToAppData = false)
    {
        var hasWorkspace = !string.IsNullOrWhiteSpace(workspaceRoot) && Directory.Exists(workspaceRoot);
        WriteSessionFile(GetSessionFilePath(workspaceRoot), state);
        if (mirrorToAppData && hasWorkspace)
        {
            WriteSessionFile(GetSessionFilePath(null), state);
        }
    }

    private static void WriteSessionFile(string path, IdeSessionState state)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(state, SessionJsonOptions);
        File.WriteAllText(path, json, Encoding.UTF8);
    }

    private string GetSessionFilePath(string? workspaceRoot)
    {
        if (!string.IsNullOrWhiteSpace(workspaceRoot) && Directory.Exists(workspaceRoot))
        {
            return Path.Combine(workspaceRoot, ".old8ide", "session.json");
        }

        var appData = !string.IsNullOrWhiteSpace(_appDataRoot)
            ? _appDataRoot
            : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "Old8Lang.Ide", "session.json");
    }

    private static string ResolveRelativePath(string path, string? rootDirectory)
    {
        if (Path.IsPathRooted(path))
        {
            return Path.GetFullPath(path);
        }

        var baseDir = rootDirectory ?? Directory.GetCurrentDirectory();
        return Path.GetFullPath(Path.Combine(baseDir, path));
    }

    private static void PopulateDirectory(FileTreeNode dirNode, int depth, int maxDepth)
    {
        if (depth >= maxDepth) return;

        try
        {
            foreach (var subDir in Directory.EnumerateDirectories(dirNode.FullPath).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(subDir);
                if (IgnoredDirectories.Contains(name)) continue;

                var child = new FileTreeNode
                {
                    Name = name,
                    FullPath = subDir,
                    IsDirectory = true
                };
                PopulateDirectory(child, depth + 1, maxDepth);
                dirNode.Children.Add(child);
            }

            foreach (var file in Directory.EnumerateFiles(dirNode.FullPath).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                dirNode.Children.Add(new FileTreeNode
                {
                    Name = Path.GetFileName(file),
                    FullPath = file,
                    IsDirectory = false
                });
            }
        }
        catch
        {
            // 忽略无权限目录
        }
    }

    private static IEnumerable<string> EnumerateWorkspaceFiles(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            IEnumerable<string> subDirs;
            try { subDirs = Directory.EnumerateDirectories(current); }
            catch { continue; }

            foreach (var d in subDirs)
            {
                if (!IgnoredDirectories.Contains(Path.GetFileName(d)))
                {
                    stack.Push(d);
                }
            }

            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(current); }
            catch { continue; }

            foreach (var f in files)
            {
                yield return f;
            }
        }
    }

    private void StartWatcher(string rootDir)
    {
        StopWatcher();
        try
        {
            _watcher = new FileSystemWatcher(rootDir)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime
            };
            _watcher.Changed += (_, e) => OnWatchedFileEvent(e.FullPath);
            _watcher.Created += (_, e) => OnWatchedFileEvent(e.FullPath);
            _watcher.Deleted += (_, e) => OnWatchedFileEvent(e.FullPath);
            _watcher.Renamed += (_, e) => OnWatchedFileEvent(e.FullPath);
            _watcher.EnableRaisingEvents = true;
        }
        catch
        {
            _watcher = null;
        }
    }

    private void OnWatchedFileEvent(string fullPath)
    {
        var segments = fullPath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (segments.Any(s => IgnoredDirectories.Contains(s)))
        {
            return;
        }

        ExternalFileChanged?.Invoke(fullPath);
    }

    private void StopWatcher()
    {
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
    }

    public void Dispose() => StopWatcher();
}
