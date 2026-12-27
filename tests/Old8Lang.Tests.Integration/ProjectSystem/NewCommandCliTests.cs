using System.Diagnostics;
using Old8Lang.ProjectManagement.Templates;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// G1 / G3 / G4：CLI new 命令分派、内置 console/library 模板、init 兼容与本地模板包端到端测试
/// </summary>
[Collection("Sequential")]
public class NewCommandCliTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _templatesHome;

    public NewCommandCliTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"old8_new_cli_{Guid.NewGuid():N}");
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
    public void G1_HelpAndList_DoNotWriteFilesAndSupportOptionOrdering()
    {
        var workDir = CreateSubDir("g1-empty");

        var helpRes = RunApp(workDir, "new", "--help");
        Assert.Equal(0, helpRes.ExitCode);
        Assert.Contains("old8lang new list", helpRes.Stdout);
        Assert.Empty(Directory.EnumerateFileSystemEntries(workDir));

        var listRes = RunApp(workDir, "new", "list");
        Assert.Equal(0, listRes.ExitCode);
        Assert.Contains("console", listRes.Stdout);
        Assert.Contains("library", listRes.Stdout);
        Assert.Empty(Directory.EnumerateFileSystemEntries(workDir));

        var tplHelp = RunApp(workDir, "new", "console", "--help");
        Assert.Equal(0, tplHelp.ExitCode);
        Assert.Contains("--tests", tplHelp.Stdout);
        Assert.Empty(Directory.EnumerateFileSystemEntries(workDir));
    }

    [Fact]
    public void G1_FourNameAndOutputCombinations_AndUnicodeWithSpacedParent()
    {
        // 1. 无 -n 无 -o：在空目录中用末段目录名
        var dir1 = CreateSubDir("DemoOne");
        var r1 = RunApp(dir1, "new", "console");
        Assert.Equal(0, r1.ExitCode);
        Assert.Equal("DemoOne", ReadProjectName(dir1));

        // 2. 仅 -n Demo：创建 ./Demo
        var dir2 = CreateSubDir("case2");
        var r2 = RunApp(dir2, "new", "console", "-n", "DemoTwo");
        Assert.Equal(0, r2.ExitCode);
        Assert.Equal("DemoTwo", ReadProjectName(Path.Combine(dir2, "DemoTwo")));

        // 3. 仅 -o ./apps/DemoThree：项目名 DemoThree，路径 ./apps/DemoThree
        var dir3 = CreateSubDir("case3");
        var r3 = RunApp(dir3, "new", "console", "-o", "./apps/DemoThree");
        Assert.Equal(0, r3.ExitCode);
        Assert.Equal("DemoThree", ReadProjectName(Path.Combine(dir3, "apps", "DemoThree")));

        // 4. 同时 -n 和 -o（且换序 + 含空格父目录 + 中文项目名）
        var dir4 = CreateSubDir("space parent dir");
        var r4 = RunApp(dir4, "new", "console", "--tests", "-o", "./apps/api", "-n", "示例项目");
        Assert.Equal(0, r4.ExitCode);
        var target4 = Path.Combine(dir4, "apps", "api");
        Assert.Equal("示例项目", ReadProjectName(target4));
        Assert.False(Directory.Exists(Path.Combine(target4, "示例项目")));
    }

    [Fact]
    public void G1_InvalidArgumentsAndInvalidDslPluginIsolation()
    {
        var workDir = CreateSubDir("g1-errors");

        Assert.Equal(1, RunApp(workDir, "new", "nonexistent").ExitCode);
        Assert.Equal(1, RunApp(workDir, "new", "console", "--unknown-flag").ExitCode);
        Assert.Equal(1, RunApp(workDir, "new", "console", "-n").ExitCode);
        Assert.Equal(1, RunApp(workDir, "new", "console", "-n", "A", "-n", "B").ExitCode);
        Assert.Equal(1, RunApp(workDir, "new", "console", "-n", "CON").ExitCode);
        Assert.Equal(1, RunApp(workDir, "new", "console", "-n", "a/b").ExitCode);
        Assert.Empty(Directory.EnumerateFileSystemEntries(workDir));

        // 所在项目配置了无效 DSL 插件，但 new 命令必须跳过插件加载并能在空子目录正常创建
        var brokenProj = CreateSubDir("broken-dsl-project");
        File.WriteAllText(Path.Combine(brokenProj, "o8package.json"), """
            {
              "projectName": "broken-host",
              "version": "1.0.0",
              "old8lang": {
                "plugins": [
                  { "packageId": "Missing.Dsl.Plugin", "entryAssembly": "Missing.dll", "entryType": "Missing.Type" }
                ]
              }
            }
            """);

        var newRes = RunApp(brokenProj, "new", "console", "-n", "CleanSub", "-o", "./sub-clean");
        Assert.True(newRes.ExitCode == 0, $"new 在含无效 DSL 插件的目录中不应加载插件: {newRes.Stdout}\n{newRes.Stderr}");
        Assert.Equal("CleanSub", ReadProjectName(Path.Combine(brokenProj, "sub-clean")));
    }

    [Fact]
    public void G3_ConsoleWithoutAndWithTests_AndFailurePropagation()
    {
        var workDir = CreateSubDir("g3-console");

        // 无 --tests
        var createPlain = RunApp(workDir, "new", "console", "-n", "HelloWorld");
        Assert.Equal(0, createPlain.ExitCode);
        var plainDir = Path.Combine(workDir, "HelloWorld");
        Assert.False(Directory.Exists(Path.Combine(plainDir, "tests")));
        Assert.DoesNotContain("\"test\"", File.ReadAllText(Path.Combine(plainDir, "o8package.json")));
        Assert.DoesNotContain("old8lang run test", File.ReadAllText(Path.Combine(plainDir, "README.md")));
        Assert.True(File.Exists(Path.Combine(plainDir, ".gitignore")));
        Assert.True(File.Exists(Path.Combine(plainDir, ".old8env")));
        Assert.True(Directory.Exists(Path.Combine(plainDir, "dll")));

        var runPlain = RunApp(plainDir, "run", "start");
        Assert.True(runPlain.ExitCode == 0, runPlain.Stdout + runPlain.Stderr);
        Assert.Contains("Hello, Old8Lang!", runPlain.Stdout);

        // 带 --tests
        var createWithTests = RunApp(workDir, "new", "console", "-n", "Calculator", "--tests", "-o", "./examples/calculator");
        Assert.True(createWithTests.ExitCode == 0, createWithTests.Stdout + createWithTests.Stderr);
        var calcDir = Path.Combine(workDir, "examples", "calculator");
        Assert.Contains("old8lang run test", File.ReadAllText(Path.Combine(calcDir, "README.md")));

        var startRes = RunApp(calcDir, "run", "start");
        Assert.True(startRes.ExitCode == 0, startRes.Stdout + startRes.Stderr);
        Assert.Contains("2 + 3 = 5", startRes.Stdout);

        var testPass = RunApp(calcDir, "run", "test");
        Assert.True(testPass.ExitCode == 0, testPass.Stdout + testPass.Stderr);

        // 故意改坏业务函数（加法改减法）-> 测试必须失败并返回非零
        var calcSrcPath = Path.Combine(calcDir, "src", "calculator.old8");
        var originalCalc = File.ReadAllText(calcSrcPath);
        File.WriteAllText(calcSrcPath, originalCalc.Replace("a + b", "a - b"));
        var testFail = RunApp(calcDir, "run", "test");
        Assert.NotEqual(0, testFail.ExitCode);

        // 恢复业务函数但移除所有测试用例 -> 零用例也必须返回非零
        File.WriteAllText(calcSrcPath, originalCalc);
        var testFilePath = Path.Combine(calcDir, "tests", "test_main.old8");
        File.WriteAllText(testFilePath, """
            TestRunner.Clear()
            results <- TestRunner.RunAll()
            stats <- TestRunner.GetStatistics(results)
            Assert.Greater(stats["total"], 0)
            Assert.Equal(0, stats["failed"])
            """);
        var zeroTestsFail = RunApp(calcDir, "run", "test");
        Assert.NotEqual(0, zeroTestsFail.ExitCode);
    }

    [Fact]
    public void G3_LibraryTemplateAndInitCompatibility()
    {
        var workDir = CreateSubDir("g3-lib");

        // new library
        var createLib = RunApp(workDir, "new", "library", "-n", "MathPkg");
        Assert.True(createLib.ExitCode == 0, createLib.Stdout + createLib.Stderr);
        var libDir = Path.Combine(workDir, "MathPkg");
        Assert.False(Directory.Exists(Path.Combine(libDir, "tests")));
        Assert.True(File.Exists(Path.Combine(libDir, "src", "index.old8")));

        var libStart = RunApp(libDir, "run", "start");
        Assert.True(libStart.ExitCode == 0, libStart.Stdout + libStart.Stderr);

        var libBuild = RunApp(libDir, "run", "build");
        Assert.True(libBuild.ExitCode == 0, libBuild.Stdout + libBuild.Stderr);

        // init --template library -y 保留已有 README.md 和 .old8env 并生成真实测试
        var initDir = CreateSubDir("g3-init-lib");
        File.WriteAllText(Path.Combine(initDir, "README.md"), "# Keep My README\n");
        File.WriteAllText(Path.Combine(initDir, ".old8env"), "CUSTOM_KEY=keep\n");

        var initRes = RunApp(initDir, "init", "-y", "--template", "library");
        Assert.True(initRes.ExitCode == 0, initRes.Stdout + initRes.Stderr);
        Assert.Equal("# Keep My README\n", File.ReadAllText(Path.Combine(initDir, "README.md")));
        Assert.Equal("CUSTOM_KEY=keep\n", File.ReadAllText(Path.Combine(initDir, ".old8env")));

        var initTest = RunApp(initDir, "run", "test");
        Assert.True(initTest.ExitCode == 0, initTest.Stdout + initTest.Stderr);
    }

    [Fact]
    public void G4_LocalTemplatePackageLifecycle_ConflictsAndCorruptRegistryRecovery()
    {
        var pkgSource = CreateLocalTwoTemplatePackage("Company.Templates", "1.0.0", "company-console", "company-worker");
        var workDir = CreateSubDir("g4-work");

        // 1. 安装双模板包
        var install1 = RunApp(workDir, "new", "install", pkgSource);
        Assert.True(install1.ExitCode == 0, install1.Stdout + install1.Stderr);

        // 2. 重复安装幂等
        var installRepeat = RunApp(workDir, "new", "install", pkgSource);
        Assert.True(installRepeat.ExitCode == 0, installRepeat.Stdout + installRepeat.Stderr);
        Assert.Contains("无需重复安装", installRepeat.Stdout);

        // 3. list 显示两个模板
        var listRes = RunApp(workDir, "new", "list");
        Assert.Equal(0, listRes.ExitCode);
        Assert.Contains("company-console", listRes.Stdout);
        Assert.Contains("company-worker", listRes.Stdout);

        // 4. 删除原目录后仍可离线生成项目
        Directory.Delete(pkgSource, recursive: true);
        var createBilling = RunApp(workDir, "new", "company-console", "-n", "Billing");
        Assert.True(createBilling.ExitCode == 0, createBilling.Stdout + createBilling.Stderr);
        var billingDir = Path.Combine(workDir, "Billing");
        var runBilling = RunApp(billingDir, "run", "start");
        Assert.True(runBilling.ExitCode == 0, runBilling.Stdout + runBilling.Stderr);
        Assert.Contains("Company Billing", runBilling.Stdout);

        // 5. 同版本但内容摘要不同 -> 拒绝安装
        var tamperedSameVer = CreateLocalTwoTemplatePackage("Company.Templates", "1.0.0", "company-console", "company-worker",
            extraLine: "PrintLine(\"tampered\")");
        var tamperRes = RunApp(workDir, "new", "install", tamperedSameVer);
        Assert.Equal(1, tamperRes.ExitCode);
        Assert.Contains("摘要不同", tamperRes.Stdout + tamperRes.Stderr);

        // 6. 与内置短名冲突 -> 整包拒绝
        var conflictBuiltIn = CreateLocalTwoTemplatePackage("Bad.BuiltInConflict", "1.0.0", "console", "other-ok");
        var conflictRes = RunApp(workDir, "new", "install", conflictBuiltIn);
        Assert.Equal(1, conflictRes.ExitCode);
        Assert.DoesNotContain("other-ok", RunApp(workDir, "new", "list").Stdout);

        // 7. 升级到 1.1.0 成功
        var pkgV2 = CreateLocalTwoTemplatePackage("Company.Templates", "1.1.0", "company-console", "company-worker",
            extraLine: "PrintLine(\"v1.1.0\")");
        var upgradeRes = RunApp(workDir, "new", "install", pkgV2);
        Assert.True(upgradeRes.ExitCode == 0, upgradeRes.Stdout + upgradeRes.Stderr);

        // 8. 卸载后移除，但不影响已生成的 Billing 项目
        var uninstallRes = RunApp(workDir, "new", "uninstall", "Company.Templates");
        Assert.True(uninstallRes.ExitCode == 0, uninstallRes.Stdout + uninstallRes.Stderr);
        Assert.DoesNotContain("company-console", RunApp(workDir, "new", "list").Stdout);
        Assert.Equal(0, RunApp(billingDir, "run", "start").ExitCode);

        // 9. 损坏 registry.json 时保留原件并继续提供内置模板
        var registryPath = Path.Combine(_templatesHome, "registry.json");
        File.WriteAllText(registryPath, "{ broken json");
        var listWithBroken = RunApp(workDir, "new", "list");
        Assert.Equal(0, listWithBroken.ExitCode);
        Assert.Contains("console", listWithBroken.Stdout);
        Assert.Equal("{ broken json", File.ReadAllText(registryPath));
    }

    private string CreateLocalTwoTemplatePackage(
        string packageId,
        string version,
        string shortName1,
        string shortName2,
        string extraLine = "")
    {
        var dir = Path.Combine(_tempDir, $"pkg-{packageId}-{version}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "o8templates.json"), $$"""
            {
              "schemaVersion": 1,
              "packageId": "{{packageId}}",
              "version": "{{version}}",
              "author": "Company",
              "templates": ["templates/{{shortName1}}", "templates/{{shortName2}}"]
            }
            """);

        WriteSimpleTemplate(Path.Combine(dir, "templates", shortName1), shortName1, extraLine);
        WriteSimpleTemplate(Path.Combine(dir, "templates", shortName2), shortName2, extraLine);
        return dir;
    }

    private static void WriteSimpleTemplate(string dir, string shortName, string extraLine)
    {
        Directory.CreateDirectory(Path.Combine(dir, "content", "src"));
        File.WriteAllText(Path.Combine(dir, "o8template.json"), $$"""
            {
              "schemaVersion": 1,
              "name": "Template {{shortName}}",
              "shortName": "{{shortName}}",
              "description": "Custom template {{shortName}}",
              "files": [
                { "source": "o8package.json", "target": "o8package.json", "mode": "project" },
                { "source": "src/main.old8", "target": "src/main.old8", "mode": "text" }
              ]
            }
            """);
        File.WriteAllText(Path.Combine(dir, "content", "o8package.json"), """
            {
              "projectName": "tpl",
              "version": "1.0.0",
              "main": "src/main.old8",
              "scripts": { "start": "run src/main.old8" }
            }
            """);
        File.WriteAllText(Path.Combine(dir, "content", "src", "main.old8"),
            $"PrintLine(\"Company {{{{ProjectName}}}}\")\n{extraLine}\n");
    }

    private string CreateSubDir(string name)
    {
        var path = Path.Combine(_tempDir, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static string ReadProjectName(string projectDir)
    {
        var config = ProjectManagement.ProjectConfig.LoadFromDirectory(projectDir);
        Assert.NotNull(config);
        return config.ProjectName;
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
