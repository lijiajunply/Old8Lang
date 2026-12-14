using Old8Lang.Tests.Shared.IO;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.Dsl;

/// <summary>
/// DSL 插件在真实 CLI 进程中的加载、三模式执行、字节码重载与错误提示。
/// </summary>
/// <remarks>
/// 使用已构建的 <c>Old8Lang.App.dll</c> 启动新进程；插件包目录由临时项目提供，
/// 覆盖 o8package.json 显式启用、References 版本解析与全新进程装配。
/// </remarks>
[Collection("Sequential")]
public class DslCliIntegrationTests
{
    private const string EchoEntryType = "Old8Lang.Tests.Shared.Dsl.EchoDslPluginFactory";
    private const string PluginPackageId = "test.echo";
    private const string PluginVersion = "1.0.0";
    private const string PluginAssemblyName = "Old8Lang.Tests.Shared.dll";

    private const string Program = "piece <- dsl echo \"\"\"\n" +
                                   "hello\n" +
                                   "\"\"\"\n" +
                                   "PrintLine(piece)\n" +
                                   "PrintLine(piece.TypeToString())\n";

    private const string ModuleProgram = "import TestDsl\n" + Program +
                                         "PrintLine(TestDsl.PluginOf(piece))\n";

    private static async Task<ProcessResult> RunCliAsync(string workingDirectory, params string[] args)
    {
        var arguments = new List<string> { BuildArtifactLocator.AppAssemblyPath };
        arguments.AddRange(args);
        return await ProcessRunner.RunAsync(
            "dotnet",
            arguments,
            workingDirectory,
            timeout: TimeSpan.FromMinutes(3));
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n");

    private static void InstallPlugin(TemporaryDirectory temp)
    {
        var packageDirectory = temp.Combine("packages", $"{PluginPackageId}@{PluginVersion}");
        Directory.CreateDirectory(packageDirectory);
        File.Copy(
            Path.Combine(AppContext.BaseDirectory, PluginAssemblyName),
            Path.Combine(packageDirectory, PluginAssemblyName));
    }

    private static void WriteProject(
        TemporaryDirectory temp,
        string entryType,
        bool installPlugin,
        string program = Program)
    {
        if (installPlugin)
        {
            InstallPlugin(temp);
        }

        temp.WriteFile("o8package.json",
            "{\n" +
            "  \"name\": \"dslcli\",\n" +
            "  \"old8lang\": {\n" +
            "    \"plugins\": [\n" +
            "      {\n" +
            $"        \"packageId\": \"{PluginPackageId}\",\n" +
            $"        \"entryAssembly\": \"{PluginAssemblyName}\",\n" +
            $"        \"entryType\": \"{entryType}\"\n" +
            "      }\n" +
            "    ]\n" +
            "  },\n" +
            "  \"References\": [\n" +
            $"    {{ \"PackageId\": \"{PluginPackageId}\", \"Version\": \"{PluginVersion}\" }}\n" +
            "  ]\n" +
            "}\n");
        temp.WriteFile("main.old8", program);
    }

    [Fact]
    public async Task Cli_InstalledPlugin_RunsSameProgramInThreeModes()
    {
        using var temp = new TemporaryDirectory("o8-dsl-cli");
        WriteProject(temp, EchoEntryType, installPlugin: true, program: ModuleProgram);

        foreach (var mode in new[] { "-f", "-il", "-vm" })
        {
            var result = await RunCliAsync(temp.Path, mode, "main.old8");

            Assert.False(result.TimedOut, $"{mode} 超时");
            Assert.Equal(0, result.ExitCode);
            var stdout = Normalize(result.StandardOutput);
            Assert.Contains("hello\n\nobject\ntest.echo\n", stdout);
        }
    }

    [Fact]
    public async Task Cli_CompileBytecode_ThenExecuteInNewProcess_ResolvesPlugin()
    {
        using var temp = new TemporaryDirectory("o8-dsl-cli");
        WriteProject(temp, EchoEntryType, installPlugin: true, program: ModuleProgram);

        var compile = await RunCliAsync(temp.Path, "-compile", "main.old8", "main.o8c");
        Assert.Equal(0, compile.ExitCode);
        Assert.Contains("编译成功", Normalize(compile.StandardOutput));

        var execute = await RunCliAsync(temp.Path, "-execute", "main.o8c");
        Assert.Equal(0, execute.ExitCode);
        Assert.Contains("hello\n\nobject\ntest.echo\n", Normalize(execute.StandardOutput));
    }

    [Fact]
    public async Task Cli_SyntaxCheck_DoesNotLoadOrValidatePluginConfig()
    {
        using var temp = new TemporaryDirectory("o8-dsl-cli");
        // 入口类型不存在：只要 -s 尝试装配插件就会失败。
        WriteProject(temp, "Missing.Plugin.Factory", installPlugin: false);

        var result = await RunCliAsync(temp.Path, "-s", "main.old8");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Syntax Test Result", Normalize(result.StandardOutput));
    }

    [Fact]
    public async Task Cli_RunWithMissingPackage_ReportsFriendlyConfigurationError()
    {
        using var temp = new TemporaryDirectory("o8-dsl-cli");
        WriteProject(temp, EchoEntryType, installPlugin: false);

        var result = await RunCliAsync(temp.Path, "-f", "main.old8");

        Assert.Equal(1, result.ExitCode);
        var stdout = Normalize(result.StandardOutput);
        Assert.Contains("DSL 插件配置无效", stdout);
        Assert.Contains("请先运行包还原/安装", stdout);
        Assert.DoesNotContain("Unhandled exception", stdout + Normalize(result.StandardError));
    }

    [Fact]
    public async Task Cli_RunWithInvalidEntryType_ReportsFriendlyConfigurationError()
    {
        using var temp = new TemporaryDirectory("o8-dsl-cli");
        WriteProject(temp, "Missing.Plugin.Factory", installPlugin: true);

        var result = await RunCliAsync(temp.Path, "-f", "main.old8");

        Assert.Equal(1, result.ExitCode);
        var stdout = Normalize(result.StandardOutput);
        Assert.Contains("DSL 插件配置无效", stdout);
        Assert.Contains("Missing.Plugin.Factory", stdout);
    }

    [Fact]
    public async Task Cli_RunWithNonFactoryEntryType_ReportsInterfaceRequirement()
    {
        using var temp = new TemporaryDirectory("o8-dsl-cli");
        WriteProject(temp, "Old8Lang.Tests.Shared.Dsl.TestDslModule", installPlugin: true);

        var result = await RunCliAsync(temp.Path, "-f", "main.old8");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("IDslPluginFactory", Normalize(result.StandardOutput));
    }

    [Fact]
    public async Task Cli_BuildDll_EmbedsPluginDependenciesAndRunsInNewProcessWithoutProjectConfig()
    {
        using var temp = new TemporaryDirectory("o8-dsl-cli");
        WriteProject(temp, EchoEntryType, installPlugin: true, program: ModuleProgram);

        var build = await RunCliAsync(temp.Path, "build-dll", "main.old8", "-o", "dist/main.dll");
        Assert.False(build.TimedOut);
        Assert.Equal(0, build.ExitCode);
        Assert.Contains("CLI DLL 编译成功", Normalize(build.StandardOutput));

        // 移除项目配置：产物必须依赖嵌入的插件描述，而不是运行期读取 o8package.json。
        File.Move(temp.Combine("o8package.json"), temp.Combine("o8package.json.bak"));

        var run = await ProcessRunner.RunAsync(
            "dotnet",
            new List<string> { "dist/main.dll" },
            temp.Path,
            timeout: TimeSpan.FromMinutes(3));

        Assert.False(run.TimedOut);
        Assert.Equal(0, run.ExitCode);
        Assert.Contains("hello\n\nobject\ntest.echo\n", Normalize(run.StandardOutput));
    }

    [Fact]
    public async Task Cli_WithoutPluginConfig_SyntaxCheckPassesButExecutionReportsMissingDsl()
    {
        using var temp = new TemporaryDirectory("o8-dsl-cli");
        temp.WriteFile("main.old8", Program);

        var syntax = await RunCliAsync(temp.Path, "-s", "main.old8");
        Assert.Equal(0, syntax.ExitCode);

        var run = await RunCliAsync(temp.Path, "-f", "main.old8");
        Assert.Equal(1, run.ExitCode);
        var stdout = Normalize(run.StandardOutput);
        Assert.Contains("DSL_PLUGIN_NOT_FOUND", stdout);
        Assert.Contains("未找到 DSL 'echo'", stdout);
    }
}
