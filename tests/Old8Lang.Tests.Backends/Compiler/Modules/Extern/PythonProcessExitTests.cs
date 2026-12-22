using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Backends.Compiler.Modules.Extern;

/// <summary>
/// 验证 CLI 使用 Python extern 后能够完成进程收尾。
/// </summary>
[Trait("Category", "Performance")]
public class PythonProcessExitTests
{
    private sealed record PythonRuntimeInfo(string Executable, string Version, string Machine, int PointerBits, string PyDll);

    private const string PythonProbeScript = """
        import json, os, sys, sysconfig, platform
        major, minor = sys.version_info[:2]
        version = "%d.%d.%d" % sys.version_info[:3]
        libdir = sysconfig.get_config_var("LIBDIR") or ""
        names = []
        for key in ("INSTSONAME", "LDLIBRARY"):
            n = sysconfig.get_config_var(key)
            if n and n not in names:
                names.append(n)
        dirs = []
        for base in (sys.base_prefix or "", sys.prefix or ""):
            if base:
                dirs.extend([base, os.path.join(base, "lib"), os.path.join(base, "lib", "python%d.%d" % (major, minor)), os.path.join(base, "DLLs")])
        if libdir:
            dirs.append(libdir)
        candidates = []
        for d in dirs:
            for n in names:
                if n:
                    candidates.append(os.path.join(d, n))
        for base in (sys.base_prefix or "", sys.prefix or ""):
            if not base:
                continue
            candidates.extend([
                os.path.join(base, "Python"),
                os.path.join(base, "lib", "libpython%d.%d.dylib" % (major, minor)),
                os.path.join(base, "lib", "libpython%d.%d.so" % (major, minor)),
                os.path.join(base, "lib", "libpython%d.%d.so.1.0" % (major, minor)),
                os.path.join(base, "python%d%d.dll" % (major, minor)),
                os.path.join(base, "python3.dll"),
            ])
        pydll = ""
        for candidate in candidates:
            if os.path.isfile(candidate):
                pydll = os.path.realpath(candidate)
                break
        print(json.dumps({
            "version": version,
            "major": major,
            "minor": minor,
            "machine": platform.machine(),
            "pointer_bits": 64 if sys.maxsize > 2**32 else 32,
            "pydll": pydll,
            "executable": sys.executable
        }))
        """;

    private static IReadOnlySet<(int Major, int Minor)> GetPythonNetSupportedVersions()
    {
        // Python.NET 的 Python.Runtime 以 TypeOffsetNNN 类型声明支持的 ABI；运行时逐项读取并映射为版本号。
        try
        {
            var runtimePath = Path.Combine(AppContext.BaseDirectory, "Python.Runtime.dll");
            var assembly = File.Exists(runtimePath)
                ? Assembly.LoadFrom(runtimePath)
                : Assembly.Load("Python.Runtime");
            var versions = new HashSet<(int, int)>();
            foreach (var type in assembly.GetTypes())
            {
                var match = Regex.Match(type.Name, @"^TypeOffset(\d{3})$");
                if (!match.Success)
                {
                    continue;
                }

                var digits = match.Groups[1].Value;
                if (int.TryParse(digits[..1], out var major) && int.TryParse(digits[1..], out var minor))
                {
                    versions.Add((major, minor));
                }
            }

            if (versions.Count > 0)
            {
                return versions;
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 反射探测失败时退回 Python.NET 3.2.1 的已知 ABI 范围。
        }

        return new HashSet<(int, int)> { (3, 11), (3, 12), (3, 13), (3, 14), (3, 15) };
    }

    private static PythonRuntimeInfo ResolveCompatiblePython()
    {
        var supported = GetPythonNetSupportedVersions();
        var expectedMachines = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => new[] { "x86_64", "amd64", "x64" },
            Architecture.Arm64 => ["arm64", "aarch64"],
            Architecture.X86 => ["i386", "i686", "x86"],
            Architecture.Arm => ["armv7l", "armv6l", "arm"],
            _ => []
        };

        var candidates = new List<string>();
        var explicitPython = Environment.GetEnvironmentVariable("PYTHONNET_PYTHON");
        if (!string.IsNullOrWhiteSpace(explicitPython))
        {
            candidates.Add(explicitPython);
        }

        for (var minor = 15; minor >= 11; minor--)
        {
            candidates.Add($"python3.{minor}");
        }
        candidates.Add("python3");

        // 即使 PATH 中默认 python3 是不受支持的 ABI，也尝试常见安装位置里的受支持解释器。
        if (OperatingSystem.IsMacOS())
        {
            for (var minor = 15; minor >= 11; minor--)
            {
                candidates.Add($"/Library/Frameworks/Python.framework/Versions/3.{minor}/bin/python3.{minor}");
                candidates.Add($"/opt/homebrew/bin/python3.{minor}");
                candidates.Add($"/usr/local/bin/python3.{minor}");
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            for (var minor = 15; minor >= 11; minor--)
            {
                candidates.Add($"/usr/bin/python3.{minor}");
                candidates.Add($"/usr/local/bin/python3.{minor}");
            }
        }

        var tried = new List<string>();
        foreach (var candidate in candidates.Distinct(StringComparer.Ordinal))
        {
            PythonRuntimeInfo? info;
            try
            {
                info = ProbePython(candidate);
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                continue;
            }

            if (info is null)
            {
                continue;
            }

            tried.Add($"{candidate}: version={info.Version}, machine={info.Machine}, pydll={info.PyDll}");
            if (string.IsNullOrEmpty(info.PyDll) || !File.Exists(info.PyDll))
            {
                continue;
            }

            if (!supported.Contains((int.Parse(info.Version.Split('.')[0]), int.Parse(info.Version.Split('.')[1]))))
            {
                continue;
            }

            if (!Environment.Is64BitProcess && info.PointerBits != 32)
            {
                continue;
            }
            if (Environment.Is64BitProcess && info.PointerBits != 64)
            {
                continue;
            }

            if (expectedMachines.Length > 0 &&
                !expectedMachines.Contains(info.Machine.ToLowerInvariant(), StringComparer.Ordinal))
            {
                continue;
            }

            return info;
        }

        throw new InvalidOperationException(
            $"未找到与 Python.NET 支持 ABI（{string.Join(", ", supported.OrderBy(v => v).Select(v => $"{v.Major}.{v.Minor}"))}）" +
            $"及进程架构（{RuntimeInformation.ProcessArchitecture}）匹配的 Python 运行时。\n" +
            $"已尝试:\n{(tried.Count == 0 ? "无可用解释器" : string.Join("\n", tried))}");
    }

    private static PythonRuntimeInfo? ProbePython(string executable)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add(PythonProbeScript);
        using var process = Process.Start(startInfo);
        if (process is null)
        {
            return null;
        }

        var stdout = process.StandardOutput.ReadToEnd();
        _ = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(5000))
        {
            try { process.Kill(entireProcessTree: true); } catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }
            return null;
        }
        if (process.ExitCode != 0)
        {
            return null;
        }

        var line = stdout.Trim().Split('\n').LastOrDefault()?.Trim();
        if (string.IsNullOrEmpty(line))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;
        return new PythonRuntimeInfo(
            root.GetProperty("executable").GetString() ?? executable,
            root.GetProperty("version").GetString() ?? "",
            root.GetProperty("machine").GetString() ?? "",
            root.GetProperty("pointer_bits").GetInt32(),
            root.GetProperty("pydll").GetString() ?? "");
    }
    /// <summary>
    /// Python extern 输出完成后必须在有限时间内退出，不能遗留 Python.NET 后台资源。
    /// </summary>
    [Fact]
    public async Task PythonExternCli_ExitsAfterExecution()
    {
        var repositoryRoot = FindRepositoryRoot();
        var scriptPath = Path.Combine(repositoryRoot, "tests", "TestFiles", "Backends", "Fixtures", "Interpreter", "test_python_simple.old8");
        var appDll = BuildArtifactLocator.FindAppAssembly();
        var python = ResolveCompatiblePython();

        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = repositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        // 显式传递与 Python.NET ABI 和当前进程架构匹配的共享库路径；
        // 不依赖子进程 PATH 中的 python3 恰好是受支持版本（例如 macOS 自带 3.9 会被 Python.NET 拒绝）。
        startInfo.Environment["PYTHONNET_PYDLL"] = python.PyDll;

        if (appDll is not null)
        {
            startInfo.ArgumentList.Add(appDll);
        }
        else
        {
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("--no-restore");
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add(BuildArtifactLocator.Configuration);
            startInfo.ArgumentList.Add("--project");
            startInfo.ArgumentList.Add(Path.Combine(repositoryRoot, "apps", "Old8Lang.App"));
            startInfo.ArgumentList.Add("--");
        }

        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add(scriptPath);

        using var process = Process.Start(startInfo);
        Assert.NotNull(process);

        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        var waitTask = process.WaitForExitAsync();
        var completed = await Task.WhenAny(waitTask, Task.Delay(TimeSpan.FromSeconds(15)));

        if (completed != waitTask)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            await Task.WhenAll(outputTask, errorTask);
            Assert.Fail($"Python extern CLI did not exit within 15 seconds.\n{await outputTask}\n{await errorTask}");
        }

        var output = await outputTask;
        var error = await errorTask;
        Assert.Equal(0, process.ExitCode);
        Assert.Contains("Result: 30", output);
        Assert.Contains("Done!", output);
        Assert.DoesNotContain("Unhandled exception", error);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Old8Lang.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("无法定位 Old8Lang 仓库根目录。");
    }
}
