using System.Text.Json;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Runner;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Tests.Integration.Ide;

/// <summary>
/// 1A 阶段验收：桌面 Ide.Core 与 VS Code 扩展共用 samples/context-contract.json，
/// 校验项目根、目标文件、工具来源、参数数组、cwd、模式、环境名与不可用原因。
/// </summary>
public class IdeContextAndToolResolutionTests
{
    private static readonly JsonDocumentOptions ContractJsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Old8Lang.slnx")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new InvalidOperationException("无法定位仓库根目录（Old8Lang.slnx）。");
        }
    }

    private static string SamplesRoot => Path.Combine(
        RepoRoot,
        "tests",
        "TestFiles",
        "Integration",
        "Ide");

    private static string ContractPath => Path.Combine(SamplesRoot, "context-contract.json");

    private static readonly string[] expectedArgs = [ "-vm", "C:/proj/src/main.old8", "--env", "dev", "-D", "DEBUG", "--profile" ];

    private static string AbsSample(string? relative) => AbsAt(SamplesRoot, relative);

    private static string AbsAt(string root, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return string.Empty;
        var normalized = relative.Replace('/', Path.DirectorySeparatorChar);
        return Path.GetFullPath(Path.Combine(root, normalized));
    }

    private sealed class PreparedSamples : IDisposable
    {
        public string Root { get; }

        private PreparedSamples(string root)
        {
            Root = root;
        }

        public static PreparedSamples Create()
        {
            var root = Path.Combine(Path.GetTempPath(), "old8lang-ide-contract-" + Guid.NewGuid().ToString("N"));
            CopyDirectory(SamplesRoot, root);

            WriteFixture(root, "fixtures/tools/Old8Lang.App.dll", "fixture");
            WriteFixture(root, "fixtures/bundled/Old8Lang.App.dll", "fixture");
            WriteFixture(root, "fixtures/repo/Old8Lang.slnx", "<Solution />");
            WriteFixture(root, "fixtures/repo/apps/Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll", "fixture");

            var pathBin = Path.Combine(root, "fixtures", "path-bin");
            Directory.CreateDirectory(pathBin);
            var executable = Path.Combine(pathBin, OperatingSystem.IsWindows() ? "old8lang.cmd" : "old8lang");
            File.WriteAllText(executable, OperatingSystem.IsWindows() ? "@echo off\r\n" : "#!/bin/sh\nexit 0\n");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(executable,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }

            return new PreparedSamples(root);
        }

        private static void WriteFixture(string root, string relativePath, string content)
        {
            var path = AbsAt(root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (var directory in Directory.GetDirectories(source))
            {
                CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
            }

            foreach (var file in Directory.GetFiles(source))
            {
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
            }
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 忽略临时目录清理失败
            }
        }
    }

    private static bool IsWithin(string path, string root)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(path));
        return relative == "." || (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative));
    }

    private static WorkspaceState LoadDesktopContext(
        WorkspaceService service,
        string documentPath,
        IReadOnlyList<string> workspaceRoots)
    {
        var containing = workspaceRoots.FirstOrDefault(root => IsWithin(documentPath, root))
            ?? workspaceRoots.FirstOrDefault()
            ?? throw new InvalidOperationException("契约缺少 workspaceRoots。");
        service.OpenFolderOrProject(containing);
        return service.ResolveDocumentContext(documentPath);
    }

    private static string ContractKind(WorkspaceKind kind) => kind switch
    {
        WorkspaceKind.Project => "project",
        WorkspaceKind.Folder => "folder",
        WorkspaceKind.SingleFile => "singleFile",
        _ => "none"
    };

    private static string ContractMode(ExecutionMode mode) => mode switch
    {
        ExecutionMode.Il => "il",
        ExecutionMode.Vm => "vm",
        _ => "interpreter"
    };

    private static ExecutionMode? ParseExplicitMode(string? raw) => raw switch
    {
        null => null,
        "" => null,
        "interpreter" => ExecutionMode.Interpreter,
        "vm" => ExecutionMode.Vm,
        "il" => ExecutionMode.Il,
        _ => throw new InvalidOperationException($"契约包含未知模式：{raw}")
    };

    private static ToolPathsResolver BuildResolverForContractTool(JsonElement input, string samplesRoot)
    {
        var resolver = new ToolPathsResolver();
        var explicitPath = input.GetProperty("explicitPath").GetString() ?? "";
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            resolver.CustomCliPath = AbsAt(samplesRoot, explicitPath);
        }

        var bundledDir = input.GetProperty("bundledDir").GetString() ?? "";
        resolver.BundledDirectoryOverride = AbsAt(samplesRoot, bundledDir);

        var pathEnv = input.GetProperty("pathEnv").GetString() ?? "";
        resolver.PathSearchOverride = string.IsNullOrWhiteSpace(pathEnv) ? "" : AbsAt(samplesRoot, pathEnv);

        var repoOverride = input.GetProperty("repositoryRootOverride").GetString() ?? "";
        resolver.RepositoryRootOverride = string.IsNullOrWhiteSpace(repoOverride) ? null : AbsAt(samplesRoot, repoOverride);

        return resolver;
    }

    private static string ToolSourceString(IdeToolSource? source) => source switch
    {
        IdeToolSource.Explicit => "explicit",
        IdeToolSource.Bundled => "bundled",
        IdeToolSource.Path => "path",
        IdeToolSource.Repository => "repository",
        _ => "none"
    };

    [Fact]
    public void SharedContract_ContextToolAndInvocation_MatchDesktopCore()
    {
        using var prepared = PreparedSamples.Create();
        var samplesRoot = prepared.Root;
        string AbsSample(string? relative) => AbsAt(samplesRoot, relative);
        string AbsExpectedArg(string arg) =>
            arg.EndsWith(".dll", StringComparison.Ordinal) || arg.EndsWith(".old8", StringComparison.Ordinal)
                ? AbsSample(arg)
                : arg;

        using var contract = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(samplesRoot, "context-contract.json")),
            ContractJsonOptions);
        var root = contract.RootElement;

        // 先解析工具契约，供调用计划复用
        var tools = new Dictionary<string, ToolResolution>(StringComparer.Ordinal);
        foreach (var toolCase in root.GetProperty("toolCases").EnumerateArray())
        {
            var id = toolCase.GetProperty("id").GetString()!;
            var platform = toolCase.TryGetProperty("platform", out var platformElement)
                ? platformElement.GetString()
                : null;
            if (platform == "unix" && OperatingSystem.IsWindows())
            {
                continue;
            }

            var input = toolCase.GetProperty("input");
            var resolver = BuildResolverForContractTool(input, samplesRoot);
            var searchRoots = input.TryGetProperty("searchRoots", out var rootsElement)
                ? rootsElement.EnumerateArray().Select(item => AbsSample(item.GetString())).Where(item => item.Length > 0).ToArray()
                : [];
            var workingDirectory = searchRoots.Length > 0 ? searchRoots[0] : samplesRoot;
            var tool = resolver.ResolveCli(workingDirectory);
            tools[id] = tool;
            var expect = toolCase.GetProperty("expect");

            Assert.True(expect.GetProperty("isAvailable").GetBoolean() == tool.IsAvailable,
                $"{id}: isAvailable 应为 {expect.GetProperty("isAvailable").GetBoolean()}，实际 {tool.IsAvailable}（{tool.Error}）");

            if (expect.GetProperty("isAvailable").GetBoolean())
            {
                Assert.Equal(expect.GetProperty("source").GetString(), ToolSourceString(tool.Source));
                var expectedCommand = expect.GetProperty("command").GetString() == "dotnet"
                    ? "dotnet"
                    : AbsSample(expect.GetProperty("command").GetString());
                Assert.Equal(expectedCommand, tool.Command);
                var expectedPrefix = expect.GetProperty("prefixArguments").EnumerateArray()
                    .Select(item => AbsExpectedArg(item.GetString()!))
                    .ToArray();
                Assert.True(expectedPrefix.SequenceEqual(tool.PrefixArguments), $"{id}: prefix 期望 [{string.Join(" | ", expectedPrefix)}]，实际 [{string.Join(" | ", tool.PrefixArguments)}]");
                Assert.Equal(AbsSample(expect.GetProperty("resolvedPath").GetString()), tool.ResolvedPath);
            }
            else
            {
                Assert.False(string.IsNullOrWhiteSpace(tool.Error), $"{id}: 不可用时必须给出原因");
                foreach (var needle in expect.GetProperty("errorContains").EnumerateArray().Select(item => item.GetString()!))
                {
                    Assert.Contains(needle, tool.Error);
                }
            }
        }

        using var workspace = new WorkspaceService();
        foreach (var contextCase in root.GetProperty("contextCases").EnumerateArray())
        {
            var id = contextCase.GetProperty("id").GetString()!;
            var documentPath = AbsSample(contextCase.GetProperty("document").GetString());
            var workspaceRoots = contextCase.GetProperty("workspaceRoots").EnumerateArray()
                .Select(item => AbsSample(item.GetString()))
                .ToArray();
            var state = LoadDesktopContext(workspace, documentPath, workspaceRoots);
            var expect = contextCase.GetProperty("expect");

            Assert.Equal(expect.GetProperty("kind").GetString(), ContractKind(state.Kind));
            Assert.Equal(AbsSample(expect.GetProperty("rootDirectory").GetString()), Path.GetFullPath(state.RootDirectory!));

            var expectedConfigPath = expect.TryGetProperty("configPath", out var configPathElement) && configPathElement.ValueKind != JsonValueKind.Null
                ? AbsSample(configPathElement.GetString())
                : null;
            Assert.Equal(expectedConfigPath,
                state.ConfigFilePath is null ? null : Path.GetFullPath(state.ConfigFilePath));

            if (expect.TryGetProperty("hasConfigError", out var hasErrorElement) && hasErrorElement.GetBoolean())
            {
                Assert.False(string.IsNullOrWhiteSpace(state.ConfigError), $"{id}: 无效清单必须给出错误");
                Assert.Contains(expect.GetProperty("errorContains").GetString()!, state.ConfigError);
                Assert.NotNull(state.ConfigFilePath);
                Assert.True(state.ConfigError!.Contains("第 ") && state.ConfigError.Contains("列"),
                    $"{id}: 无效清单错误应包含行列定位，实际：{state.ConfigError}");
                Assert.Null(state.ProjectConfig);
                continue;
            }

            Assert.True(string.IsNullOrWhiteSpace(state.ConfigError), $"{id}: 不应出现配置错误：{state.ConfigError}");
            var project = state.ProjectConfig;
            if (expect.TryGetProperty("projectName", out var projectNameElement))
            {
                Assert.NotNull(project);
                Assert.Equal(projectNameElement.GetString(), project.ProjectName);
                Assert.Equal(expect.GetProperty("main").GetString(), project.Main);
                Assert.Equal(expect.GetProperty("runtime").GetString(), project.Old8Lang.Runtime);
                var expectedEnvNames = expect.GetProperty("environmentNames").EnumerateArray()
                    .Select(item => item.GetString()!)
                    .ToArray();
                Assert.Equal(expectedEnvNames, project.Old8Lang.Environments.Keys.ToArray());
            }

            var environment = contextCase.GetProperty("environment").GetString();
            var explicitMode = ParseExplicitMode(contextCase.GetProperty("explicitMode").GetString());
            var runConfig = new RunConfiguration
            {
                EntryFilePath = documentPath,
                ExplicitMode = explicitMode,
                EnvironmentName = environment,
                WorkingDirectory = state.RootDirectory
            };
            var mode = workspace.ResolveExecutionMode(runConfig, state);
            Assert.Equal(expect.GetProperty("mode").GetString(), ContractMode(mode));

            var envVars = workspace.ResolveEnvironmentVariables(runConfig, state);
            AssertEnvironmentVariables(expect.GetProperty("environmentVariables"), envVars);
        }

        foreach (var invocation in root.GetProperty("invocationCases").EnumerateArray())
        {
            _ = invocation.GetProperty("id").GetString()!;
            var documentPath = AbsSample(invocation.GetProperty("document").GetString());
            var workspaceRoots = invocation.GetProperty("workspaceRoots").EnumerateArray()
                .Select(item => AbsSample(item.GetString()))
                .ToArray();
            var state = LoadDesktopContext(workspace, documentPath, workspaceRoots);
            var environment = invocation.GetProperty("environment").GetString();
            var explicitMode = ParseExplicitMode(invocation.GetProperty("explicitMode").GetString());
            var runConfig = new RunConfiguration
            {
                EntryFilePath = documentPath,
                ExplicitMode = explicitMode,
                EnvironmentName = environment,
                WorkingDirectory = state.RootDirectory
            };
            var mode = workspace.ResolveExecutionMode(runConfig, state);
            var tool = tools[invocation.GetProperty("toolCase").GetString()!];
            var expect = invocation.GetProperty("expect");

            Assert.Equal(AbsSample(expect.GetProperty("target").GetString()), Path.GetFullPath(documentPath));
            var targetUri = new Uri(documentPath);
            Assert.True(targetUri.IsFile);
            Assert.Equal(expect.GetProperty("targetUriScheme").GetString(), targetUri.Scheme);
            Assert.Equal(Path.GetFullPath(documentPath), Path.GetFullPath(targetUri.LocalPath));

            Assert.Equal(AbsSample(expect.GetProperty("cwd").GetString()), Path.GetFullPath(state.RootDirectory!));
            Assert.Equal(expect.GetProperty("toolSource").GetString(), ToolSourceString(tool.Source));
            Assert.Equal(expect.GetProperty("mode").GetString(), ContractMode(mode));
            Assert.Equal(expect.GetProperty("environmentName").GetString() is { Length: > 0 } envName ? envName : null,
                runConfig.EnvironmentName);

            var runArgs = ProcessRunnerService.BuildRunArguments(
                documentPath,
                mode,
                preprocessorSymbols: null,
                extraArgs: null,
                syntaxCheckOnly: false,
                perfOutputJsonPath: null,
                perfDetailed: false,
                environmentName: environment);
            var combinedArgs = tool.PrefixArguments.Concat(runArgs).Select(arg =>
                arg == documentPath ? arg : AbsExpectedArg(arg)).ToArray();
            var expectedArgs = expect.GetProperty("arguments").EnumerateArray()
                .Select(item => AbsExpectedArg(item.GetString()!))
                .ToArray();
            Assert.Equal(expectedArgs, combinedArgs);

            var envVars = workspace.ResolveEnvironmentVariables(runConfig, state);
            AssertEnvironmentVariables(expect.GetProperty("environmentVariables"), envVars);
        }

        foreach (var scriptCase in root.GetProperty("scriptCases").EnumerateArray())
        {
            _ = scriptCase.GetProperty("id").GetString()!;
            var documentPath = AbsSample(scriptCase.GetProperty("document").GetString());
            var workspaceRoots = scriptCase.GetProperty("workspaceRoots").EnumerateArray()
                .Select(item => AbsSample(item.GetString()))
                .ToArray();
            var state = LoadDesktopContext(workspace, documentPath, workspaceRoots);
            var tool = tools[scriptCase.GetProperty("toolCase").GetString()!];
            var scriptName = scriptCase.GetProperty("script").GetString()!;
            var expect = scriptCase.GetProperty("expect");

            Assert.Equal(AbsSample(expect.GetProperty("cwd").GetString()), Path.GetFullPath(state.RootDirectory!));
            Assert.Equal("由项目脚本决定执行模式", expect.GetProperty("sourceLabel").GetString());
            var scriptArgs = ProcessRunnerService.BuildScriptArguments(scriptName);
            Assert.DoesNotContain("--env", scriptArgs);
            Assert.DoesNotContain("-f", scriptArgs);
            Assert.DoesNotContain("-vm", scriptArgs);
            Assert.DoesNotContain("-il", scriptArgs);
            var combined = tool.PrefixArguments.Concat(scriptArgs).Select(AbsExpectedArg).ToArray();
            var expected = expect.GetProperty("arguments").EnumerateArray()
                .Select(item => AbsExpectedArg(item.GetString()!))
                .ToArray();
            Assert.Equal(expected, combined);
            // 脚本调用不会附加任何执行模式参数（run 本身由脚本内容决定模式）
            Assert.Equal("run", scriptArgs[0]);
            Assert.Equal(scriptName, scriptArgs[1]);
        }
    }

    private static void AssertEnvironmentVariables(JsonElement expected, IReadOnlyDictionary<string, string> actual)
    {
        var expectedMap = expected.EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value.GetString()!);
        Assert.Equal(expectedMap.Count, actual.Count);
        foreach (var (key, value) in expectedMap)
        {
            Assert.True(actual.TryGetValue(key, out var actualValue), $"缺少环境变量 {key}");
            Assert.Equal(value, actualValue);
        }
    }

    [Fact]
    public void ToolPathsResolver_WorkerAndLsp_AreResolvedIndependently()
    {
        var temp = Path.Combine(Path.GetTempPath(), "old8lang-tool-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            File.WriteAllText(Path.Combine(temp, "Old8Lang.Tooling.Worker.dll"), "worker fixture");
            var resolver = new ToolPathsResolver
            {
                BundledDirectoryOverride = temp,
                PathSearchOverride = "",
                RepositoryRootOverride = temp
            };

            var worker = resolver.ResolveWorker(temp);
            Assert.True(worker.IsAvailable);
            Assert.Equal(IdeToolSource.Bundled, worker.Source);
            Assert.EndsWith("Old8Lang.Tooling.Worker.dll", worker.ResolvedPath);

            var lsp = resolver.ResolveLsp(temp);
            Assert.False(lsp.IsAvailable);
            Assert.Contains("未找到", lsp.Error);

            var cli = resolver.ResolveCli(temp);
            Assert.False(cli.IsAvailable);
            Assert.Contains("未找到", cli.Error);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Fact]
    public void ToolPathsResolver_ExplicitInvalid_ReportsRepairAndNeverFallsBack()
    {
        using var prepared = PreparedSamples.Create();
        var samplesRoot = prepared.Root;
        string Abs(string? relative) => AbsAt(samplesRoot, relative);

        var resolver = new ToolPathsResolver
        {
            CustomCliPath = Path.Combine(samplesRoot, "fixtures", "missing-cli.dll"),
            BundledDirectoryOverride = Abs("fixtures/bundled"),
            PathSearchOverride = Abs("fixtures/path-bin"),
            RepositoryRootOverride = Abs("fixtures/repo")
        };

        var cli = resolver.ResolveCli(samplesRoot);
        Assert.False(cli.IsAvailable);
        Assert.Null(cli.Source);
        Assert.Contains("显式配置", cli.Error);
        Assert.Contains("路径不存在", cli.Error);
        Assert.Contains("请修复", cli.Error);

        var lsp = new ToolPathsResolver
        {
            CustomLspPath = Path.Combine(samplesRoot, "fixtures", "missing-lsp.dll"),
            BundledDirectoryOverride = Abs("fixtures/bundled")
        }.ResolveLsp(samplesRoot);
        Assert.False(lsp.IsAvailable);
        Assert.Contains("显式配置", lsp.Error);
    }

    [Fact]
    public void ToolPathsResolver_PathCli_IsNeverUsedForLspOrWorker()
    {
        using var prepared = PreparedSamples.Create();
        var samplesRoot = prepared.Root;
        var resolver = new ToolPathsResolver
        {
            BundledDirectoryOverride = AbsAt(samplesRoot, "fixtures/tools-missing"),
            PathSearchOverride = AbsAt(samplesRoot, "fixtures/path-bin"),
            RepositoryRootOverride = AbsAt(samplesRoot, "fixtures/repo")
        };

        var cli = resolver.ResolveCli(samplesRoot);
        Assert.True(cli.IsAvailable);
        Assert.Equal(IdeToolSource.Path, cli.Source);
        Assert.Equal(AbsAt(samplesRoot, OperatingSystem.IsWindows() ? "fixtures/path-bin/old8lang.cmd" : "fixtures/path-bin/old8lang"), cli.Command);

        var lsp = resolver.ResolveLsp(samplesRoot);
        Assert.False(lsp.IsAvailable);
        Assert.NotEqual(IdeToolSource.Path, lsp.Source);
        Assert.Contains("未找到", lsp.Error);
        Assert.DoesNotContain("PATH", lsp.Error);

        var worker = resolver.ResolveWorker(samplesRoot);
        Assert.False(worker.IsAvailable);
        Assert.NotEqual(IdeToolSource.Path, worker.Source);
        Assert.Contains("未找到", worker.Error);
    }

    [Fact]
    public void ToolPathsResolver_PrefersNewestRepositoryBuildConfiguration()
    {
        var root = Path.Combine(Path.GetTempPath(), "old8lang-tool-newest-" + Guid.NewGuid().ToString("N"));
        var debugDir = Path.Combine(root, "Old8Lang.LanguageServer", "bin", "Debug", "net10.0");
        var releaseDir = Path.Combine(root, "Old8Lang.LanguageServer", "bin", "Release", "net10.0");
        Directory.CreateDirectory(debugDir);
        Directory.CreateDirectory(releaseDir);
        try
        {
            File.WriteAllText(Path.Combine(root, "Old8Lang.slnx"), "<Solution />");
            var debugDll = Path.Combine(debugDir, "Old8Lang.LanguageServer.dll");
            var releaseDll = Path.Combine(releaseDir, "Old8Lang.LanguageServer.dll");
            File.WriteAllText(debugDll, "debug");
            File.WriteAllText(releaseDll, "release");
            var now = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(debugDll, now.AddMinutes(-10));
            File.SetLastWriteTimeUtc(releaseDll, now);

            var resolver = new ToolPathsResolver
            {
                BundledDirectoryOverride = Path.Combine(root, "missing-bundled"),
                RepositoryRootOverride = root
            };

            var first = resolver.ResolveLsp(root);
            Assert.True(first.IsAvailable);
            Assert.Equal(IdeToolSource.Repository, first.Source);
            Assert.Equal(releaseDll, first.ResolvedPath);

            File.SetLastWriteTimeUtc(debugDll, now.AddMinutes(10));
            var second = resolver.ResolveLsp(root);
            Assert.Equal(debugDll, second.ResolvedPath);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void WorkspaceService_NestedManifest_UsesNearestAndInvalidDoesNotFallBackToParent()
    {
        var temp = Path.Combine(Path.GetTempPath(), "old8lang-context-" + Guid.NewGuid().ToString("N"));
        var standaloneRoot = Path.Combine(Path.GetTempPath(), "old8lang-standalone-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(temp, "child", "src"));
            Directory.CreateDirectory(Path.Combine(temp, "child", "broken"));
            Directory.CreateDirectory(Path.Combine(temp, "child", "plain"));
            File.WriteAllText(Path.Combine(temp, "o8package.json"), """{"projectName":"parent","old8lang":{"runtime":"vm"}}""");
            File.WriteAllText(Path.Combine(temp, "child", "o8package.json"), """{"projectName":"child","old8lang":{"runtime":"il"}}""");
            var childMain = Path.Combine(temp, "child", "src", "main.old8");
            File.WriteAllText(childMain, "PrintLine(\"child\")\n");
            var brokenConfig = Path.Combine(temp, "child", "broken", "o8package.json");
            File.WriteAllText(brokenConfig, "{\n  \"projectName\": \"broken\",\n  \"scripts\": {\n");
            var brokenDoc = Path.Combine(temp, "child", "broken", "x.old8");
            File.WriteAllText(brokenDoc, "PrintLine(\"broken\")\n");
            var plainDoc = Path.Combine(temp, "child", "plain", "y.old8");
            File.WriteAllText(plainDoc, "PrintLine(\"plain\")\n");
            Directory.CreateDirectory(standaloneRoot);
            var outsideDoc = Path.Combine(standaloneRoot, "solo.old8");
            File.WriteAllText(outsideDoc, "PrintLine(\"solo\")\n");

            using var service = new WorkspaceService();
            service.OpenFolderOrProject(temp);

            var nested = service.ResolveDocumentContext(childMain);
            Assert.Equal(WorkspaceKind.Project, nested.Kind);
            Assert.Equal("child", nested.ProjectConfig?.ProjectName);
            Assert.Equal(Path.Combine(temp, "child"), nested.RootDirectory);

            var broken = service.ResolveDocumentContext(brokenDoc);
            Assert.Equal(WorkspaceKind.Project, broken.Kind);
            Assert.Null(broken.ProjectConfig);
            Assert.Equal(Path.Combine(temp, "child", "broken"), broken.RootDirectory);
            Assert.NotNull(broken.ConfigError);
            Assert.Contains(brokenConfig, broken.ConfigError);
            Assert.Contains("第 4 行", broken.ConfigError);

            var plain = service.ResolveDocumentContext(plainDoc);
            Assert.Equal("child", plain.ProjectConfig?.ProjectName);
            Assert.Equal(Path.Combine(temp, "child"), plain.RootDirectory);

            var outside = service.ResolveDocumentContext(outsideDoc);
            Assert.Equal(WorkspaceKind.SingleFile, outside.Kind);
            Assert.Equal(standaloneRoot, outside.RootDirectory);

            // 切到无清单的普通目录：文件上下文回退工作区根，独立文件用文件目录
            Directory.CreateDirectory(Path.Combine(temp, "plainworkspace"));
            var plainWorkspaceDoc = Path.Combine(temp, "plainworkspace", "a.old8");
            File.WriteAllText(plainWorkspaceDoc, "PrintLine(1)\n");
            service.OpenFolderOrProject(Path.Combine(temp, "plainworkspace"));
            var fallback = service.ResolveDocumentContext(plainWorkspaceDoc);
            Assert.Equal(WorkspaceKind.Folder, fallback.Kind);
            Assert.Equal(Path.Combine(temp, "plainworkspace"), fallback.RootDirectory);

            service.OpenSingleFile(outsideDoc);
            var single = service.ResolveDocumentContext(outsideDoc);
            Assert.Equal(WorkspaceKind.SingleFile, single.Kind);
            Assert.Equal(standaloneRoot, single.RootDirectory);
            // 单文件打开状态下，其它属于项目的文档仍按最近清单归属项目
            var standaloneInProject = service.ResolveDocumentContext(childMain);
            Assert.Equal(WorkspaceKind.Project, standaloneInProject.Kind);
            Assert.Equal("child", standaloneInProject.ProjectConfig?.ProjectName);
        }
        finally
        {
            Directory.Delete(temp, true);
            if (Directory.Exists(standaloneRoot)) Directory.Delete(standaloneRoot, true);
        }
    }

    [Fact]
    public void WorkspaceService_EnvironmentAndModePriority_FollowsContract()
    {
        var docA = AbsSample("项目 A/src/main.old8");
        using var service = new WorkspaceService();
        var state = LoadDesktopContext(service, docA, [AbsSample("项目 A"), AbsSample("项目 B")]);

        Assert.Equal(ExecutionMode.Interpreter,
            service.ResolveExecutionMode(new RunConfiguration(), state));
        Assert.Equal(ExecutionMode.Vm,
            service.ResolveExecutionMode(new RunConfiguration { EnvironmentName = "dev" }, state));
        Assert.Equal(ExecutionMode.Il,
            service.ResolveExecutionMode(new RunConfiguration { EnvironmentName = "dev", ExplicitMode = ExecutionMode.Il }, state));
        Assert.Equal(ExecutionMode.Interpreter,
            service.ResolveExecutionMode(new RunConfiguration { EnvironmentName = "missing" }, state));

        var envVars = service.ResolveEnvironmentVariables(new RunConfiguration { EnvironmentName = "dev" }, state);
        Assert.Equal("A-dev", envVars["APP_LABEL"]);
        var configDoc = AbsSample("项目 B/src/app.old8");
        var stateB = LoadDesktopContext(service, configDoc, [AbsSample("项目 A"), AbsSample("项目 B")]);
        Assert.Equal("ide-sample-b", stateB.ProjectConfig?.ProjectName);
        Assert.Equal(ExecutionMode.Vm,
            service.ResolveExecutionMode(new RunConfiguration(), stateB));
        Assert.Equal(ExecutionMode.Interpreter,
            service.ResolveExecutionMode(new RunConfiguration { EnvironmentName = "prod" }, stateB));
        Assert.Equal("B-prod",
            service.ResolveEnvironmentVariables(new RunConfiguration { EnvironmentName = "prod" }, stateB)["APP_LABEL"]);
    }

    [Fact]
    public void WorkspaceService_DoesNotInjectGenericDotEnvFiles()
    {
        var temp = Path.Combine(Path.GetTempPath(), "old8lang-env-guard-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(temp, "src"));
            File.WriteAllText(Path.Combine(temp, "o8package.json"), """
                {"projectName":"env-guard","old8lang":{"environments":{"dev":{"env":{"FROM_PROJECT":"yes"}}}}}
                """);
            File.WriteAllText(Path.Combine(temp, ".env"), "SECRET_FROM_DOTENV=1\n");
            File.WriteAllText(Path.Combine(temp, ".old8env.local"), "SECRET_FROM_LOCAL=1\n");
            var doc = Path.Combine(temp, "src", "main.old8");
            File.WriteAllText(doc, "PrintLine(1)\n");

            using var service = new WorkspaceService();
            service.OpenFolderOrProject(temp);
            var state = service.ResolveDocumentContext(doc);
            var envVars = service.ResolveEnvironmentVariables(new RunConfiguration { EnvironmentName = "dev" }, state);
            Assert.Single(envVars);
            Assert.Equal("yes", envVars["FROM_PROJECT"]);
            Assert.DoesNotContain("SECRET_FROM_DOTENV", envVars.Keys);
            Assert.DoesNotContain("SECRET_FROM_LOCAL", envVars.Keys);

            var noEnv = service.ResolveEnvironmentVariables(new RunConfiguration(), state);
            Assert.Empty(noEnv);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Fact]
    public void ProcessRunner_BuildArguments_OrderAndEnvironmentFlag()
    {
        var args = ProcessRunnerService.BuildRunArguments(
            "C:/proj/src/main.old8",
            ExecutionMode.Vm,
            preprocessorSymbols: ["DEBUG", " "],
            extraArgs: ["--profile"],
            syntaxCheckOnly: false,
            perfOutputJsonPath: null,
            perfDetailed: false,
            environmentName: "dev");
        Assert.Equal("-vm", args[0]);
        Assert.Equal(
            expectedArgs,
            args);

        var check = ProcessRunnerService.BuildRunArguments(
            "main.old8",
            ExecutionMode.Il,
            syntaxCheckOnly: true,
            environmentName: null);
        Assert.Equal(["-s", "main.old8"], check);

        var withPerf = ProcessRunnerService.BuildRunArguments(
            "main.old8",
            ExecutionMode.Interpreter,
            perfOutputJsonPath: "report.json",
            perfDetailed: true,
            environmentName: "dev");
        Assert.Equal(["-f", "main.old8", "--env", "dev", "--perf", "--perf-detailed", "--perf-output", "report.json"], withPerf);
    }
}
