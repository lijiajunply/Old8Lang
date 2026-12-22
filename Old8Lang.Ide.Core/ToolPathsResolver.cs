using System.Diagnostics;

namespace Old8Lang.Ide.Core;

public enum IdeToolKind
{
    Cli,
    Lsp,
    Worker
}

public enum IdeToolSource
{
    Explicit,
    Bundled,
    Path,
    Repository
}

/// <summary>
/// 一次工具探测结果：记录来源、实际启动命令与不可用原因，供 UI 展示并按同一结果启动进程。
/// </summary>
public sealed record ToolResolution(
    IdeToolKind Kind,
    IdeToolSource? Source,
    string? Command,
    IReadOnlyList<string> PrefixArguments,
    string? ResolvedPath,
    string? Error = null)
{
    public bool IsAvailable => Error is null && !string.IsNullOrWhiteSpace(Command);

    public string DisplayPath => ResolvedPath ?? Command ?? "(未找到)";

    public string SourceLabel => Source switch
    {
        IdeToolSource.Explicit => "显式配置",
        IdeToolSource.Bundled => "随附工具",
        IdeToolSource.Path => "PATH",
        IdeToolSource.Repository => "开发仓库",
        _ => "未解析"
    };

    public string Summary => IsAvailable
        ? $"{SourceLabel}: {DisplayPath}"
        : $"不可用: {Error ?? "未找到工具"}";

    public ProcessStartInfo CreateStartInfo(IEnumerable<string> arguments, string? workingDirectory)
    {
        if (!IsAvailable)
        {
            throw new InvalidOperationException(Error ?? $"未找到 {Kind} 工具。");
        }

        var psi = new ProcessStartInfo
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };

        if (!string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory))
        {
            psi.WorkingDirectory = workingDirectory;
        }

        psi.FileName = Command!;
        foreach (var arg in PrefixArguments)
        {
            psi.ArgumentList.Add(arg);
        }

        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        return psi;
    }
}

/// <summary>
/// 解析 Old8Lang.App、Old8Lang.LanguageServer、Old8Lang.Tooling.Worker 的启动命令。
/// 顺序：显式配置 → 随附同目录工具 → PATH 中的 old8lang → 已识别的开发仓库。
/// 显式配置无效时不静默回退，而是返回可展示、可修复的错误。
/// </summary>
public sealed class ToolPathsResolver
{
    public string? CustomCliPath { get; set; }
    public string? CustomLspPath { get; set; }
    public string? CustomWorkerPath { get; set; }
    public string? RepositoryRootOverride { get; set; }

    /// <summary>测试注入用 PATH 搜索目录；为空时读取进程 PATH。</summary>
    public string? PathSearchOverride { get; set; }

    /// <summary>测试注入用随附工具目录；为空时使用应用基础目录。</summary>
    public string? BundledDirectoryOverride { get; set; }

    public ProcessStartInfo CreateCliStartInfo(IEnumerable<string> arguments, string? workingDirectory = null)
        => ResolveCli(workingDirectory).CreateStartInfo(arguments, workingDirectory);

    public ProcessStartInfo CreateLspStartInfo(string? workingDirectory = null)
        => ResolveLsp(workingDirectory).CreateStartInfo([], workingDirectory);

    public ProcessStartInfo CreateWorkerStartInfo(string? workingDirectory = null)
        => ResolveWorker(workingDirectory).CreateStartInfo([], workingDirectory);

    public ToolResolution ResolveCli(string? workingDirectory = null)
        => Resolve(IdeToolKind.Cli, CustomCliPath, "Old8Lang.App", Path.Combine("apps", "Old8Lang.App"), workingDirectory);

    public ToolResolution ResolveLsp(string? workingDirectory = null)
        => Resolve(IdeToolKind.Lsp, CustomLspPath, "Old8Lang.LanguageServer", "Old8Lang.LanguageServer", workingDirectory);

    public ToolResolution ResolveWorker(string? workingDirectory = null)
        => Resolve(IdeToolKind.Worker, CustomWorkerPath, "Old8Lang.Tooling.Worker", Path.Combine("apps", "Old8Lang.Tooling.Worker"), workingDirectory);

    public string? FindRepositoryRoot(string? startDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(RepositoryRootOverride))
        {
            return Directory.Exists(RepositoryRootOverride)
                ? Path.GetFullPath(RepositoryRootOverride)
                : null;
        }

        var starts = new List<string>();
        if (!string.IsNullOrWhiteSpace(startDirectory)) starts.Add(startDirectory);
        starts.Add(AppContext.BaseDirectory);
        starts.Add(Directory.GetCurrentDirectory());

        foreach (var start in starts)
        {
            var dir = new DirectoryInfo(start);
            if (!dir.Exists) continue;

            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Old8Lang.slnx")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }
        }

        return null;
    }

    private ToolResolution Resolve(
        IdeToolKind kind,
        string? customPath,
        string assemblyName,
        string relativeProjectDir,
        string? workingDirectory)
    {
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            var explicitPath = customPath.Trim();
            if (File.Exists(explicitPath))
            {
                return FromFile(kind, IdeToolSource.Explicit, Path.GetFullPath(explicitPath));
            }

            return Unavailable(kind,
                $"显式配置的 {kind} 路径不存在：{explicitPath}。请修复设置中的工具路径，或清空后重新自动探测。");
        }

        var bundled = ResolveBundled(kind, assemblyName);
        if (bundled is not null)
        {
            return bundled;
        }

        if (kind == IdeToolKind.Cli)
        {
            var onPath = ResolveFromPath(kind);
            if (onPath is not null)
            {
                return onPath;
            }
        }

        if (!string.IsNullOrWhiteSpace(RepositoryRootOverride) &&
            !Directory.Exists(RepositoryRootOverride))
        {
            return Unavailable(kind,
                $"显式配置的源码仓库目录不存在：{RepositoryRootOverride}。请修复设置或清空后重新自动探测。");
        }

        var repository = ResolveFromRepository(kind, assemblyName, relativeProjectDir, workingDirectory);
        if (repository is not null)
        {
            return repository;
        }

        var hint = kind == IdeToolKind.Cli
            ? $"未找到 {kind} 工具。请安装 old8lang 并确保它在 PATH 中，或在设置中指定有效的工具路径。"
            : $"未找到 {kind} 工具。请确认随附工具完整、在设置中指定有效的工具路径，或构建对应项目。";
        return Unavailable(kind, hint);
    }

    private ToolResolution? ResolveBundled(IdeToolKind kind, string assemblyName)
    {
        var exeName = OperatingSystem.IsWindows() ? $"{assemblyName}.exe" : assemblyName;
        var baseDir = string.IsNullOrWhiteSpace(BundledDirectoryOverride)
            ? AppContext.BaseDirectory
            : BundledDirectoryOverride!;

        // 优先查找隔离边车目录 tools/<AssemblyName>/，避免边车依赖覆盖 IDE 自身程序集；
        // 其次兼容平铺同目录发布产物。优先 .dll 经由 dotnet 启动，避免跨平台/测试目录 apphost 签名问题。
        string[] candidateDirs =
        [
            Path.Combine(baseDir, "tools", assemblyName),
            baseDir
        ];

        foreach (var dir in candidateDirs)
        {
            var dllPath = Path.Combine(dir, $"{assemblyName}.dll");
            if (File.Exists(dllPath))
            {
                return FromFile(kind, IdeToolSource.Bundled, dllPath);
            }

            var exePath = Path.Combine(dir, exeName);
            if (File.Exists(exePath))
            {
                return FromFile(kind, IdeToolSource.Bundled, exePath);
            }
        }

        return null;
    }

    private ToolResolution? ResolveFromPath(IdeToolKind kind)
    {
        if (kind != IdeToolKind.Cli)
        {
            return null;
        }

        var pathValue = PathSearchOverride ?? Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathValue))
        {
            return null;
        }

        var names = OperatingSystem.IsWindows()
            ? new[] { "old8lang.exe", "old8lang.cmd", "old8lang.bat" }
            : ["old8lang"];

        foreach (var directory in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Directory.Exists(directory)) continue;

            foreach (var name in names)
            {
                var candidate = Path.Combine(directory, name);
                if (IsExecutableFile(candidate))
                {
                    return FromFile(kind, IdeToolSource.Path, Path.GetFullPath(candidate));
                }
            }
        }

        return null;
    }

    private ToolResolution? ResolveFromRepository(
        IdeToolKind kind,
        string assemblyName,
        string relativeProjectDir,
        string? workingDirectory)
    {
        var repoRoot = FindRepositoryRoot(workingDirectory);
        if (repoRoot is null)
        {
            return null;
        }

        var exeName = OperatingSystem.IsWindows() ? $"{assemblyName}.exe" : assemblyName;
#if DEBUG
        string[] configs = ["Debug", "Release"];
#else
        string[] configs = ["Release", "Debug"];
#endif
        var candidates = new List<(string Path, DateTime Modified)>();
        foreach (var config in configs)
        {
            var binDir = Path.Combine(repoRoot, relativeProjectDir, "bin", config, "net10.0");
            var binDll = Path.Combine(binDir, $"{assemblyName}.dll");
            if (File.Exists(binDll))
            {
                candidates.Add((binDll, File.GetLastWriteTimeUtc(binDll)));
                continue;
            }

            var binExe = Path.Combine(binDir, exeName);
            if (File.Exists(binExe))
            {
                candidates.Add((binExe, File.GetLastWriteTimeUtc(binExe)));
            }
        }

        if (candidates.Count > 0)
        {
            // 开发仓库中 Debug 与 Release 可能同时存在；选择最新构建产物，
            // 避免 IDE 启动旧配置的 LanguageServer 而看不到刚构建的语言服务改动。
            var newest = candidates
                .OrderByDescending(candidate => candidate.Modified)
                .First();
            return FromFile(kind, IdeToolSource.Repository, newest.Path);
        }

        var csproj = Path.Combine(repoRoot, relativeProjectDir, $"{assemblyName}.csproj");
        if (File.Exists(csproj))
        {
            return new ToolResolution(
                kind,
                IdeToolSource.Repository,
                "dotnet",
                ["run", "--no-build", "--project", csproj, "--"],
                csproj);
        }

        return null;
    }

    private static ToolResolution FromFile(IdeToolKind kind, IdeToolSource source, string filePath)
    {
        if (filePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return new ToolResolution(kind, source, "dotnet", [filePath], filePath);
        }

        return new ToolResolution(kind, source, filePath, [], filePath);
    }

    private static ToolResolution Unavailable(IdeToolKind kind, string error)
        => new(kind, null, null, [], null, error);

    private static bool IsExecutableFile(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            return true;
        }

        try
        {
            var mode = File.GetUnixFileMode(path);
            const UnixFileMode executeBits =
                UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            return (mode & executeBits) != 0;
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return false;
        }
    }
}
