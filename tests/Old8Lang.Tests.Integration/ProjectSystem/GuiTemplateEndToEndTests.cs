using System.Diagnostics;
using System.Text.Json;
using Old8Lang.ProjectManagement;
using Old8Lang.ProjectManagement.Templates;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// GUI 官方模板端到端：清单/帮助、两种 --tests 分支、路径与名称限制、无桌面逻辑测试、模式拒绝。
/// </summary>
[Collection("Sequential")]
public class GuiTemplateEndToEndTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _templatesHome;
    private static readonly string[] disallowedTemplateExtensions = [ ".cs", ".csproj", ".xaml", ".axaml", ".sln", ".dll", ".props", ".targets" ];

    public GuiTemplateEndToEndTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"old8_gui_e2e_{Guid.NewGuid():N}");
        _templatesHome = Path.Combine(_tempDir, ".templates-home");
        Directory.CreateDirectory(_tempDir);
        Directory.CreateDirectory(_templatesHome);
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
    public void P3_ListAndHelp_ExposeGuiTemplateWithOnlyTestsParameter()
    {
        var workDir = CreateSubDir("list-help");

        var list = RunApp(workDir, "new", "list");
        Assert.True(list.ExitCode == 0, list.Stdout + list.Stderr);
        Assert.Contains("gui", list.Stdout);
        Assert.Empty(Directory.EnumerateFileSystemEntries(workDir));

        var json = RunApp(workDir, "new", "list", "--json");
        Assert.True(json.ExitCode == 0, json.Stdout + json.Stderr);
        using var doc = JsonDocument.Parse(json.Stdout);
        var gui = doc.RootElement.GetProperty("templates").EnumerateArray()
            .First(t => t.GetProperty("shortName").GetString() == "gui");
        Assert.Equal("GUI Desktop Application", gui.GetProperty("name").GetString());
        var requirement = gui.GetProperty("runtimeRequirement").GetString() ?? string.Empty;
        Assert.Contains("桌面环境", requirement);
        Assert.Contains("GUI 组件", requirement);
        Assert.Contains("解释模式", requirement);

        var parameters = gui.GetProperty("parameters").EnumerateArray().ToList();
        var tests = Assert.Single(parameters);
        Assert.Equal("tests", tests.GetProperty("name").GetString());
        Assert.Equal("bool", tests.GetProperty("type").GetString());
        Assert.False(tests.GetProperty("default").GetBoolean());

        var help = RunApp(workDir, "new", "gui", "--help");
        Assert.True(help.ExitCode == 0, help.Stdout + help.Stderr);
        Assert.Contains("GUI Desktop Application (gui)", help.Stdout);
        Assert.Contains("运行要求", help.Stdout);
        Assert.Contains("--tests", help.Stdout);
        Assert.Contains("开关", help.Stdout);
        Assert.DoesNotContain("--port", help.Stdout);
        Assert.DoesNotContain("--platform", help.Stdout);
        Assert.DoesNotContain("--theme", help.Stdout);
        Assert.Empty(Directory.EnumerateFileSystemEntries(workDir));
    }

    [Fact]
    public void P3_NewGuiWithoutTests_GeneratesPureSourceProject_AndRejectsNonEmptyTarget()
    {
        var parent = CreateSubDir("space parent dir");
        var create = RunApp(parent, "new", "gui", "-n", "Counter", "-o", "./apps/Counter App");
        Assert.True(create.ExitCode == 0, create.Stdout + create.Stderr);

        var projectDir = Path.Combine(parent, "apps", "Counter App");
        Assert.True(Directory.Exists(projectDir));
        Assert.False(Directory.Exists(Path.Combine(projectDir, "tests")));

        var config = ProjectConfig.LoadFromDirectory(projectDir)!;
        Assert.Equal("Counter", config.ProjectName);
        Assert.Equal("src/main.old8", config.Main);
        Assert.Equal("interpreter", config.Framework);
        Assert.Equal("interpreter", config.Old8Lang.Runtime);
        Assert.Equal("run src/main.old8", config.Scripts["start"]);
        Assert.False(config.Scripts.ContainsKey("test"));

        var main = File.ReadAllText(Path.Combine(projectDir, "src", "main.old8"));
        Assert.Contains("import \"Gui\"", main);
        Assert.Contains("import \"./counter.old8\"", main);
        Assert.Contains("Gui.Run(\"Counter\", Body)", main);
        Assert.Contains("NextCount(count.Get())", main);

        var counter = File.ReadAllText(Path.Combine(projectDir, "src", "counter.old8"));
        Assert.Contains("func NextCount(value)", counter);
        Assert.DoesNotContain("Gui", counter);

        var readme = File.ReadAllText(Path.Combine(projectDir, "README.md"));
        Assert.Contains("解释模式", readme);
        Assert.Contains("old8lang -f src/main.old8", readme);
        Assert.DoesNotContain("old8lang run test", readme);
        Assert.True(File.Exists(Path.Combine(projectDir, ".gitignore")));

        var files = Directory.EnumerateFiles(projectDir, "*", SearchOption.AllDirectories).ToList();
        Assert.All(files, file =>
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            Assert.DoesNotContain(ext, disallowedTemplateExtensions);
            var name = Path.GetFileName(file);
            Assert.NotEqual("NuGet.config", name);
            Assert.NotEqual("packages.config", name);
        });

        var syntax = RunApp(projectDir, "-s", "src/main.old8");
        Assert.True(syntax.ExitCode == 0, syntax.Stdout + syntax.Stderr);

        var chinese = RunApp(parent, "new", "gui", "-n", "计数器演示");
        Assert.True(chinese.ExitCode == 0, chinese.Stdout + chinese.Stderr);
        var chineseMain = File.ReadAllText(Path.Combine(parent, "计数器演示", "src", "main.old8"));
        Assert.Contains("Gui.Run(\"计数器演示\", Body)", chineseMain);
        Assert.Equal("计数器演示", ProjectConfig.LoadFromDirectory(Path.Combine(parent, "计数器演示"))!.ProjectName);

        var occupied = CreateSubDir("occupied");
        var marker = Path.Combine(occupied, "keep.txt");
        File.WriteAllText(marker, "keep");
        var refused = RunApp(parent, "new", "gui", "-n", "Blocked", "-o", occupied);
        Assert.Equal(1, refused.ExitCode);
        Assert.Contains("不为空", refused.Stdout + refused.Stderr);
        Assert.Equal("keep", File.ReadAllText(marker));
    }

    [Fact]
    public void P3_NewGuiWithTests_RunsHeadlessLogicTests_AcrossAllThreeModes()
    {
        var workDir = CreateSubDir("gui tests");
        var create = RunApp(workDir, "new", "gui", "-n", "Counter", "--tests");
        Assert.True(create.ExitCode == 0, create.Stdout + create.Stderr);
        var projectDir = Path.Combine(workDir, "Counter");

        var testFile = Path.Combine(projectDir, "tests", "test_main.old8");
        Assert.True(File.Exists(testFile));
        var testSource = File.ReadAllText(testFile);
        Assert.Contains("../src/counter.old8", testSource);
        Assert.DoesNotContain("import \"Gui\"", testSource);
        Assert.Contains("NextCount(0)", testSource);
        Assert.Contains("NextCount(1)", testSource);

        using (var package = JsonDocument.Parse(File.ReadAllText(Path.Combine(projectDir, "o8package.json"))))
        {
            Assert.Equal("run tests/test_main.old8", package.RootElement.GetProperty("scripts").GetProperty("test").GetString());
        }

        Assert.Contains("old8lang run test", File.ReadAllText(Path.Combine(projectDir, "README.md")));

        var headless = RunApp(projectDir, "-f", "tests/test_main.old8");
        Assert.True(headless.ExitCode == 0, headless.Stdout + headless.Stderr);
        var headlessIl = RunApp(projectDir, "-il", "tests/test_main.old8");
        Assert.True(headlessIl.ExitCode == 0, headlessIl.Stdout + headlessIl.Stderr);
        var headlessAlias = RunApp(projectDir, "-c", "tests/test_main.old8");
        Assert.True(headlessAlias.ExitCode == 0, headlessAlias.Stdout + headlessAlias.Stderr);
        var headlessVm = RunApp(projectDir, "-vm", "tests/test_main.old8");
        Assert.True(headlessVm.ExitCode == 0, headlessVm.Stdout + headlessVm.Stderr);
        var scriptRun = RunApp(projectDir, "run", "test");
        Assert.True(scriptRun.ExitCode == 0, scriptRun.Stdout + scriptRun.Stderr);

        // 无窗口子脚本在三种模式和 -c 别名下均能直接导入 Gui 并调用 counter 逻辑（不初始化图形平台）
        var probeScript = Path.Combine(projectDir, "tests", "gui_headless_probe.old8");
        File.WriteAllText(probeScript, """
            import "Gui"
            import "../src/counter.old8"
            c <- Gui.State(0)
            c.Set(NextCount(c.Get()))
            t <- Gui.Text("计数 " + c.Get().ToStr()).FontSize(24)
            PrintLine("probe=" + t.Text)
            """);
        foreach (var modeFlag in new[] { "-f", "-il", "-c", "-vm" })
        {
            var probe = RunApp(projectDir, modeFlag, probeScript);
            Assert.True(probe.ExitCode == 0, $"{modeFlag}: {probe.Stdout}{probe.Stderr}");
            Assert.Contains("probe=计数 1", probe.Stdout);
        }
    }

    [Fact]
    public void P3_ProjectNameRestrictions_PreventUnsafeGuiTitleInterpolation()
    {
        var workDir = CreateSubDir("bad names");
        foreach (var bad in new[] { "Bad\"Quote", "Bad\\Slash", "Bad:Name", "Bad Name", "Bad/Slash" })
        {
            var res = RunApp(workDir, "new", "gui", "-n", bad);
            Assert.NotEqual(0, res.ExitCode);
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(workDir));

        var ok = RunApp(workDir, "new", "gui", "-n", "Gui-App_1.2");
        Assert.True(ok.ExitCode == 0, ok.Stdout + ok.Stderr);
        var main = File.ReadAllText(Path.Combine(workDir, "Gui-App_1.2", "src", "main.old8"));
        Assert.Contains("Gui.Run(\"Gui-App_1.2\", Body)", main);
    }

    private string CreateSubDir(string name)
    {
        var path = Path.Combine(_tempDir, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private (int ExitCode, string Stdout, string Stderr) RunApp(string workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false
        };
        psi.Environment[TemplateStore.StoreHomeEnvVar] = _templatesHome;
        psi.ArgumentList.Add(BuildArtifactLocator.AppAssemblyPath);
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
