using System.Diagnostics;

namespace Old8Lang.Ide.Core;

/// <summary>
/// 解析 Old8Lang.App、Old8Lang.LanguageServer、Old8Lang.Tooling.Worker 的启动命令。
/// 同时支持已发布同目录二进制与源码开发目录（bin/Debug|Release/net10.0）。
/// </summary>
public sealed class ToolPathsResolver
{
    public string? CustomCliPath { get; set; }
    public string? CustomLspPath { get; set; }
    public string? CustomWorkerPath { get; set; }
    public string? RepositoryRootOverride { get; set; }

    public ProcessStartInfo CreateCliStartInfo(IEnumerable<string> arguments, string? workingDirectory = null)
        => CreateToolStartInfo(CustomCliPath, "Old8Lang.App", Path.Combine("apps", "Old8Lang.App"), arguments, workingDirectory);

    public ProcessStartInfo CreateLspStartInfo(string? workingDirectory = null)
        => CreateToolStartInfo(CustomLspPath, "Old8Lang.LanguageServer", "Old8Lang.LanguageServer", [], workingDirectory);

    public ProcessStartInfo CreateWorkerStartInfo(string? workingDirectory = null)
        => CreateToolStartInfo(CustomWorkerPath, "Old8Lang.Tooling.Worker", Path.Combine("apps", "Old8Lang.Tooling.Worker"), [], workingDirectory);

    public string? FindRepositoryRoot()
    {
        if (!string.IsNullOrWhiteSpace(RepositoryRootOverride) && Directory.Exists(RepositoryRootOverride))
        {
            return RepositoryRootOverride;
        }

        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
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

    private ProcessStartInfo CreateToolStartInfo(
        string? customPath,
        string assemblyName,
        string relativeProjectDir,
        IEnumerable<string> arguments,
        string? workingDirectory)
    {
        var resolved = ResolveBinary(customPath, assemblyName, relativeProjectDir);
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

        if (resolved is not null)
        {
            if (resolved.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                psi.FileName = "dotnet";
                psi.ArgumentList.Add(resolved);
            }
            else
            {
                psi.FileName = resolved;
            }
        }
        else
        {
            var repoRoot = FindRepositoryRoot();
            var csproj = repoRoot is not null
                ? Path.Combine(repoRoot, relativeProjectDir, $"{assemblyName}.csproj")
                : null;
            if (csproj is not null && File.Exists(csproj))
            {
                psi.FileName = "dotnet";
                psi.ArgumentList.Add("run");
                psi.ArgumentList.Add("--no-build");
                psi.ArgumentList.Add("--project");
                psi.ArgumentList.Add(csproj);
                psi.ArgumentList.Add("--");
            }
            else
            {
                psi.FileName = assemblyName;
            }
        }

        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        return psi;
    }

    private string? ResolveBinary(string? customPath, string assemblyName, string relativeProjectDir)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
        {
            return customPath;
        }

        var exeName = OperatingSystem.IsWindows() ? $"{assemblyName}.exe" : assemblyName;
        var baseDir = AppContext.BaseDirectory;

        // 1. 同目录发布产物（优先 .dll 经由 dotnet 启动，避免跨平台/测试目录 apphost 签名问题）
        var siblingDll = Path.Combine(baseDir, $"{assemblyName}.dll");
        if (File.Exists(siblingDll)) return siblingDll;

        var siblingExe = Path.Combine(baseDir, exeName);
        if (File.Exists(siblingExe)) return siblingExe;

        // 2. 源码仓库内已编译产物（优先匹配当前构型，再回退另一构型）
        var repoRoot = FindRepositoryRoot();
        if (repoRoot is not null)
        {
#if DEBUG
            string[] configs = ["Debug", "Release"];
#else
            string[] configs = ["Release", "Debug"];
#endif
            foreach (var config in configs)
            {
                var binDir = Path.Combine(repoRoot, relativeProjectDir, "bin", config, "net10.0");
                var binDll = Path.Combine(binDir, $"{assemblyName}.dll");
                if (File.Exists(binDll)) return binDll;

                var binExe = Path.Combine(binDir, exeName);
                if (File.Exists(binExe)) return binExe;
            }
        }

        return null;
    }
}
