using System.Text;
using Old8Lang.ProjectManagement;
using Old8Lang.ProjectManagement.Templates;

namespace Old8Lang.App.Commands;

/// <summary>
/// old8lang init - 项目初始化命令（保留交互与旧参数兼容，底层复用 ProjectConfigFactory 与真实测试模板）
/// </summary>
public class InitCommand : ICommand
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public string Name => "init";
    public string Description => "初始化 Old8Lang 项目";

    public string Help => @"
用法: old8lang init [选项]

选项:
  -y, --yes              使用默认配置快速创建
  --template <模板>       使用指定模板（library/application）
  -h, --help             显示帮助信息

示例:
  old8lang init                    # 交互式创建项目
  old8lang init -y                 # 使用默认配置
  old8lang init --template library  # 使用库模板

提示:
  如需使用新项目模板系统，请运行 'old8lang new --help'。
";

    public int Execute(string[] args)
    {
        if (args.Contains("-h") || args.Contains("--help"))
        {
            ExecutionOutput.WriteLine(Help);
            return 0;
        }

        // 检查是否已存在项目配置
        var projectRoot = CommandHelper.FindProjectRoot();
        if (projectRoot != null)
        {
            CommandHelper.PrintError($"当前目录已存在 Old8Lang 项目: {projectRoot}");
            CommandHelper.PrintInfo("如果要重新初始化，请先删除 o8package.json");
            return 1;
        }

        var useDefaults = args.Contains("-y") || args.Contains("--yes");
        var template = GetTemplate(args);

        ProjectConfig config;
        if (useDefaults)
        {
            config = CreateDefaultConfig();
            CommandHelper.PrintInfo("使用默认配置创建项目...");
        }
        else
        {
            config = CreateInteractiveConfig();
        }

        var isLibrary = false;
        if (!string.IsNullOrEmpty(template))
        {
            isLibrary = ApplyTemplate(config, template);
        }

        var currentDir = Directory.GetCurrentDirectory();
        if (!TryValidateAndCreateProjectStructure(currentDir, config, isLibrary, out var errorMessage))
        {
            CommandHelper.PrintError(errorMessage);
            return 1;
        }

        CommandHelper.PrintSuccess("项目初始化完成！");
        ExecutionOutput.WriteLine();
        ExecutionOutput.WriteLine("项目信息:");
        ExecutionOutput.WriteLine($"  名称: {config.ProjectName}");
        ExecutionOutput.WriteLine($"  版本: {config.Version}");
        ExecutionOutput.WriteLine($"  描述: {config.Description}");
        ExecutionOutput.WriteLine();
        ExecutionOutput.WriteLine("下一步:");
        ExecutionOutput.WriteLine("  1. old8lang install <包名>  - 添加依赖包");
        ExecutionOutput.WriteLine("  2. old8lang install         - 安装所有依赖");
        ExecutionOutput.WriteLine($"  3. old8lang run {config.Main}  - 运行主文件");

        return 0;
    }

    private ProjectConfig CreateDefaultConfig()
    {
        var dirName = new DirectoryInfo(Directory.GetCurrentDirectory()).Name;
        var projectName = dirName.ToLowerInvariant().Replace(" ", "-");
        return ProjectConfigFactory.CreateApplicationConfig(
            projectName: projectName,
            description: $"{dirName} project",
            includeTests: true);
    }

    private ProjectConfig CreateInteractiveConfig()
    {
        ExecutionOutput.WriteLine();
        ExecutionOutput.WriteLine("========================================");
        ExecutionOutput.WriteLine("  Old8Lang 项目初始化");
        ExecutionOutput.WriteLine("========================================");
        ExecutionOutput.WriteLine();

        var dirName = new DirectoryInfo(Directory.GetCurrentDirectory()).Name;
        var defaultName = dirName.ToLowerInvariant().Replace(" ", "-");

        var name = CommandHelper.ReadLine("项目名称", defaultName) ?? defaultName;
        var version = CommandHelper.ReadLine("项目版本", "1.0.0") ?? "1.0.0";
        var description = CommandHelper.ReadLine("项目描述", $"{name} project") ?? $"{name} project";
        var author = CommandHelper.ReadLine("作者", "") ?? "";
        var license = CommandHelper.ReadLine("License", "MIT") ?? "MIT";
        var main = CommandHelper.ReadLine("入口文件", "src/main.old8") ?? "src/main.old8";
        var old8LangVersion = CommandHelper.ReadLine("Old8Lang 版本", "^1.0.0") ?? "^1.0.0";

        ExecutionOutput.WriteLine();

        return ProjectConfigFactory.CreateApplicationConfig(
            projectName: name,
            version: version,
            description: description,
            author: author,
            license: license,
            main: main,
            old8LangVersion: old8LangVersion,
            includeTests: true);
    }

    private static bool TryValidateAndCreateProjectStructure(
        string projectRoot,
        ProjectConfig config,
        bool isLibrary,
        out string errorMessage)
    {
        errorMessage = string.Empty;
        string normalizedMain;
        try
        {
            normalizedMain = TemplateValidator.ValidateRelativePath(config.Main ?? "src/main.old8", "main");
            config.Main = normalizedMain;
        }
        catch (TemplateException ex)
        {
            errorMessage = $"入口文件路径无效: {ex.Message}";
            return false;
        }

        // 构造待写入文件列表（保留既有文件，写入前先检查类型冲突）
        var filesToEnsure = new List<(string RelativePath, string Content)>();

        if (isLibrary)
        {
            filesToEnsure.Add((normalizedMain, """
                // 类库入口模块

                func Add(a:int, b:int) -> int {
                    return a + b
                }

                func Greet(name:string) -> string {
                    return "Hello, " + name + "!"
                }
                """));

            var importPathFromTests = ComputeRelativeImportPath("tests/test_main.old8", normalizedMain);
            filesToEnsure.Add(("tests/test_main.old8", $$"""
                // 单元测试入口
                import "{{importPathFromTests}}"

                TestRunner.Clear()

                TestRunner.Describe("library", () -> {
                    TestRunner.It("adds numbers", () -> {
                        Assert.Equal(5, Add(2, 3))
                    })

                    TestRunner.It("greets by name", () -> {
                        Assert.Equal("Hello, Old8Lang!", Greet("Old8Lang"))
                    })
                })

                results <- TestRunner.RunAll()
                TestRunner.PrintSummary(results)
                stats <- TestRunner.GetStatistics(results)
                Assert.Greater(stats["total"], 0)
                Assert.Equal(0, stats["failed"])
                """));
        }
        else
        {
            var mainDirRel = Path.GetDirectoryName(normalizedMain)?.Replace('\\', '/');
            var calcRelPath = string.IsNullOrEmpty(mainDirRel) ? "calculator.old8" : $"{mainDirRel}/calculator.old8";
            var importCalcFromMain = "./calculator.old8";
            var importCalcFromTests = ComputeRelativeImportPath("tests/test_main.old8", calcRelPath);

            filesToEnsure.Add((calcRelPath, """
                // 示例业务模块
                func Add(a:int, b:int) -> int {
                    return a + b
                }
                """));

            filesToEnsure.Add((normalizedMain, $$"""
                // 主程序入口
                import "{{importCalcFromMain}}"

                PrintLine("Hello, Old8Lang!")
                sum <- Add(2, 3)
                PrintLine("2 + 3 = " + sum.ToStr())
                """));

            filesToEnsure.Add(("tests/test_main.old8", $$"""
                // 单元测试入口
                import "{{importCalcFromTests}}"

                TestRunner.Clear()

                TestRunner.Describe("calculator", () -> {
                    TestRunner.It("adds positive numbers", () -> {
                        Assert.Equal(5, Add(2, 3))
                    })

                    TestRunner.It("adds with zero", () -> {
                        Assert.Equal(7, Add(7, 0))
                    })
                })

                results <- TestRunner.RunAll()
                TestRunner.PrintSummary(results)
                stats <- TestRunner.GetStatistics(results)
                Assert.Greater(stats["total"], 0)
                Assert.Equal(0, stats["failed"])
                """));
        }

        filesToEnsure.Add(("README.md", $"""
            # {config.ProjectName}

            {config.Description}

            ## 安装

            ```bash
            old8lang install
            ```

            ## 运行

            ```bash
            old8lang run {normalizedMain}
            ```

            ## 测试

            ```bash
            old8lang run tests/test_main.old8
            ```

            ## License

            {config.License}
            """));

        filesToEnsure.Add((".gitignore", """
            # 忽略 dll 目录
            dll/

            # 忽略 dist 目录
            dist/

            # 忽略环境文件
            .old8env.local
            .old8env.*.local
            """));

        foreach (var (envFile, envContent) in ProjectConfigFactory.CreateDefaultEnvFileContents())
        {
            filesToEnsure.Add((envFile, envContent));
        }

        var requiredDirs = new[] { "dll", "tests" };

        // 写入前预检冲突（避免破坏已有文件）
        foreach (var dir in requiredDirs)
        {
            var fullDir = Path.Combine(projectRoot, dir);
            if (File.Exists(fullDir))
            {
                errorMessage = $"初始化冲突: '{dir}' 已作为文件存在，无法创建目录。";
                return false;
            }
        }

        foreach (var (relPath, _) in filesToEnsure)
        {
            var fullPath = Path.Combine(projectRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            if (Directory.Exists(fullPath))
            {
                errorMessage = $"初始化冲突: '{relPath}' 已作为目录存在，无法写入文件。";
                return false;
            }

            var parent = Path.GetDirectoryName(fullPath);
            while (!string.IsNullOrEmpty(parent) &&
                   !string.Equals(Path.GetFullPath(parent), Path.GetFullPath(projectRoot), StringComparison.Ordinal))
            {
                if (File.Exists(parent))
                {
                    errorMessage = $"初始化冲突: 路径 '{relPath}' 的父路径 '{parent}' 是文件。";
                    return false;
                }
                parent = Path.GetDirectoryName(parent);
            }
        }

        // 执行写入（不覆盖已有文件）
        var createdFiles = new List<string>();
        try
        {
            foreach (var dir in requiredDirs)
            {
                var fullDir = Path.Combine(projectRoot, dir);
                if (!Directory.Exists(fullDir))
                {
                    Directory.CreateDirectory(fullDir);
                    CommandHelper.PrintSuccess($"创建目录: {dir}");
                }
            }

            foreach (var (relPath, content) in filesToEnsure)
            {
                var fullPath = Path.Combine(projectRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(fullPath))
                {
                    continue;
                }

                var dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllText(fullPath, content + "\n", Utf8NoBom);
                createdFiles.Add(fullPath);
                CommandHelper.PrintSuccess($"创建文件: {relPath}");
            }

            config.SaveToDirectory(projectRoot);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            foreach (var f in createdFiles)
            {
                try { if (File.Exists(f)) File.Delete(f); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
            }

            errorMessage = $"初始化项目文件失败: {ex.Message}";
            return false;
        }
    }

    private static string ComputeRelativeImportPath(string fromRelativeFile, string toRelativeFile)
    {
        var fromDir = Path.GetDirectoryName(fromRelativeFile.Replace('/', Path.DirectorySeparatorChar)) ?? string.Empty;
        var fakeRoot = Path.Combine(Path.GetTempPath(), "old8_rel_root");
        var fromFull = Path.Combine(fakeRoot, fromDir);
        var toFull = Path.Combine(fakeRoot, toRelativeFile.Replace('/', Path.DirectorySeparatorChar));
        var rel = Path.GetRelativePath(fromFull, toFull).Replace('\\', '/');
        if (!rel.StartsWith("./", StringComparison.Ordinal) && !rel.StartsWith("../", StringComparison.Ordinal))
        {
            rel = "./" + rel;
        }

        return rel;
    }

    private static string? GetTemplate(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--template" && i + 1 < args.Length)
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static bool ApplyTemplate(ProjectConfig config, string template)
    {
        switch (template.ToLowerInvariant())
        {
            case "library":
                config.Main = "src/index.old8";
                config.Scripts["start"] = "run src/index.old8";
                config.Scripts["dev"] = "-f src/index.old8 --env development";
                config.Scripts["prod"] = "-f src/index.old8 --env production";
                config.Scripts["build"] = "build-dll src/index.old8";
                CommandHelper.PrintInfo("应用库模板");
                return true;

            case "application":
            case "app":
                CommandHelper.PrintInfo("应用应用程序模板");
                return false;

            default:
                CommandHelper.PrintWarning($"未知模板: {template}，使用默认模板");
                return false;
        }
    }
}
