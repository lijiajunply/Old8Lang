using System.Diagnostics;
using System.Text.Json;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// 验证 old8lang init 生成的脚本模板与 run &lt;script&gt; 前缀兼容及参数透传。
/// </summary>
[Collection("Sequential")]
public class InitAndRunScriptTests : IDisposable
{
    private readonly string _tempDir;

    public InitAndRunScriptTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"old8_init_run_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略临时目录清理错误
        }
    }

    [Fact]
    public void InitDefaultTemplate_GeneratedScriptsExecuteViaRunCommand()
    {
        var appDll = ResolveAppDllPath();

        var initRes = RunApp(appDll, _tempDir, "init", "-y");
        Assert.True(initRes.ExitCode == 0, $"init -y 失败: {initRes.Stdout}\n{initRes.Stderr}");

        var configPath = Path.Combine(_tempDir, "o8package.json");
        Assert.True(File.Exists(configPath));

        using var doc = JsonDocument.Parse(File.ReadAllText(configPath));
        var scripts = doc.RootElement.GetProperty("scripts");
        Assert.Equal("run src/main.old8", scripts.GetProperty("start").GetString());
        Assert.Equal("run tests/test_main.old8", scripts.GetProperty("test").GetString());
        Assert.Equal("-f src/main.old8 --env development", scripts.GetProperty("dev").GetString());
        Assert.Equal("-f src/main.old8 --env production", scripts.GetProperty("prod").GetString());

        foreach (var scriptName in new[] { "start", "test", "dev", "prod" })
        {
            var res = RunApp(appDll, _tempDir, "run", scriptName);
            Assert.True(res.ExitCode == 0, $"run {scriptName} 失败: {res.Stdout}\n{res.Stderr}");
        }
    }

    [Fact]
    public void RunProjectScript_StripsLegacyOld8LangPrefix()
    {
        var appDll = ResolveAppDllPath();

        var initRes = RunApp(appDll, _tempDir, "init", "-y");
        Assert.True(initRes.ExitCode == 0, $"init -y 失败: {initRes.Stdout}\n{initRes.Stderr}");

        var configPath = Path.Combine(_tempDir, "o8package.json");
        var raw = File.ReadAllText(configPath);
        var updated = raw.Replace(
            "\"start\": \"run src/main.old8\"",
            "\"start\": \"old8lang run src/main.old8\",\n    \"legacyApp\": \"Old8Lang.App -f src/main.old8\",\n    \"vmRun\": \"old8lang -vm src/main.old8\"");
        File.WriteAllText(configPath, updated);

        foreach (var scriptName in new[] { "start", "legacyApp", "vmRun" })
        {
            var res = RunApp(appDll, _tempDir, "run", scriptName);
            Assert.True(res.ExitCode == 0, $"run {scriptName} 失败: {res.Stdout}\n{res.Stderr}");
            Assert.Contains("Hello, Old8Lang!", res.Stdout);
        }
    }

    [Fact]
    public void PrintWithoutTrailingNewline_RawStdoutPreserved()
    {
        var appDll = ResolveAppDllPath();
        var script = Path.Combine(_tempDir, "raw-output.old8");
        File.WriteAllText(script, "Print(\"tail\")");

        var res = RunApp(appDll, _tempDir, "-f", script);

        Assert.Equal(0, res.ExitCode);
        Assert.Equal("tail", res.Stdout);
        Assert.Equal("", res.Stderr);
    }

    private static string ResolveAppDllPath() => BuildArtifactLocator.AppAssemblyPath;

    private static (int ExitCode, string Stdout, string Stderr) RunApp(
        string appDll,
        string workingDirectory,
        params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(appDll);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(30_000), "Old8Lang.App 进程执行超时");
        return (process.ExitCode, stdout, stderr);
    }
}
