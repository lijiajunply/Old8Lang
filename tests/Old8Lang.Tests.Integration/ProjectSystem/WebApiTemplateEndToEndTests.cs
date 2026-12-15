using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Old8Lang.NetLib;
using Old8Lang.Tests.Shared.IO;

namespace Old8Lang.Tests.ProjectManagement;

/// <summary>
/// WebAPI 模板与项目矩阵验收：生成校验、测试脚本、三模式启动、环境优先级与端口生命周期。
/// </summary>
[Collection("Sequential")]
public class WebApiTemplateEndToEndTests : IDisposable
{
    private const string IlMarker = "IL Compile Time :";
    private const string VmMarker = "VM Execution Time :";

    private readonly string _tempDir;
    private readonly string _templatesHome;
    private readonly WebApiCliHarness _harness;

    public WebApiTemplateEndToEndTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"old8_webapi_e2e_{Guid.NewGuid():N}");
        _templatesHome = Path.Combine(_tempDir, ".templates-home");
        Directory.CreateDirectory(_tempDir);
        Directory.CreateDirectory(_templatesHome);
        _harness = new WebApiCliHarness(_templatesHome);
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
        catch
        {
            // 忽略临时目录清理错误
        }
    }

    [Fact]
    public async Task A01_GenerationHelpValidationAndOptionalTests()
    {
        var workDir = CreateSubDir("a01-generation");

        var help = await _harness.RunAsync(workDir, ["new", "webapi", "--help"]);
        Assert.Equal(0, help.ExitCode);
        Assert.Contains("运行要求: 支持解释、IL 与虚拟机模式（默认解释）", help.StandardOutput);
        Assert.Contains("--tests", help.StandardOutput);
        Assert.Contains("--port <int>", help.StandardOutput);
        Assert.Contains("范围: 1..65535, 默认: 8080", help.StandardOutput);
        Assert.Empty(Directory.EnumerateFileSystemEntries(workDir));

        var bad0 = await _harness.RunAsync(workDir, ["new", "webapi", "-n", "Bad0", "--port", "0"]);
        var bad65536 = await _harness.RunAsync(workDir, ["new", "webapi", "-n", "Bad65536", "--port", "65536"]);
        Assert.Equal(1, bad0.ExitCode);
        Assert.Equal(1, bad65536.ExitCode);
        Assert.Empty(Directory.EnumerateFileSystemEntries(workDir));

        var port = WebApiHttpServer.FindAvailableLoopbackPort();
        var withTests = await _harness.RunAsync(
            workDir,
            ["new", "webapi", "-n", "HelloApi", "--port", port.ToString(), "--tests"]);
        Assert.True(withTests.ExitCode == 0, withTests.StandardOutput + withTests.StandardError);
        var projectDir = Path.Combine(workDir, "HelloApi");

        Assert.True(File.Exists(Path.Combine(projectDir, ".old8env")));
        Assert.True(File.Exists(Path.Combine(projectDir, "src", "main.old8")));
        Assert.True(File.Exists(Path.Combine(projectDir, "src", "services", "hello.old8")));
        Assert.True(File.Exists(Path.Combine(projectDir, "tests", "test_main.old8")));
        Assert.True(File.Exists(Path.Combine(projectDir, "requests.http")));
        Assert.True(File.Exists(Path.Combine(projectDir, "README.md")));
        Assert.Contains($"OLD8_WEB_PORT={port}", File.ReadAllText(Path.Combine(projectDir, ".old8env")));
        Assert.Contains($"127.0.0.1:{port}", File.ReadAllText(Path.Combine(projectDir, "requests.http")));

        var packageText = File.ReadAllText(Path.Combine(projectDir, "o8package.json"));
        using (var package = JsonDocument.Parse(packageText))
        {
            var scripts = package.RootElement.GetProperty("scripts");
            foreach (var scriptName in new[]
                     {
                         "start", "start-il", "start-vm",
                         "dev", "dev-il", "dev-vm",
                         "prod", "prod-il", "prod-vm",
                         "test", "test-il", "test-vm"
                     })
            {
                Assert.True(scripts.TryGetProperty(scriptName, out _), $"缺少脚本: {scriptName}");
            }

            Assert.Equal("interpreter",
                package.RootElement.GetProperty("old8lang").GetProperty("runtime").GetString());
        }

        var readme = File.ReadAllText(Path.Combine(projectDir, "README.md"));
        Assert.Contains("old8lang run test", readme);
        Assert.Contains("start-il", readme);
        Assert.Contains("start-vm", readme);
        Assert.Contains("test-il", readme);
        Assert.Contains("test-vm", readme);

        var withoutTests = await _harness.RunAsync(
            workDir,
            ["new", "webapi", "-n", "NoTests", "--port", WebApiHttpServer.FindAvailableLoopbackPort().ToString()]);
        Assert.True(withoutTests.ExitCode == 0, withoutTests.StandardOutput + withoutTests.StandardError);
        var noTestsDir = Path.Combine(workDir, "NoTests");
        Assert.False(Directory.Exists(Path.Combine(noTestsDir, "tests")));
        Assert.DoesNotContain("\"test\"", File.ReadAllText(Path.Combine(noTestsDir, "o8package.json")));
        Assert.DoesNotContain("old8lang run test", File.ReadAllText(Path.Combine(noTestsDir, "README.md")));
    }

    [Fact]
    public async Task A02_NewAndLegacyTemplateTests_AndIntentionalFailure()
    {
        var workDir = CreateSubDir("a02-tests");
        var generated = await GenerateProjectAsync(workDir, "WithTests", withTests: true);
        var projectDir = generated.ProjectDir;

        foreach (var args in new[]
                 {
                     new[] { "run", "test" },
                     new[] { "run", "test-il" },
                     new[] { "run", "test-vm" },
                     new[] { "-f", "tests/test_main.old8" },
                     new[] { "-il", "tests/test_main.old8" },
                     new[] { "-vm", "tests/test_main.old8" }
                 })
        {
            var result = await _harness.RunAsync(projectDir, args);
            Assert.True(result.ExitCode == 0, $"{string.Join(' ', args)} 失败:\n{result.StandardOutput}\n{result.StandardError}");
            Assert.Contains("总测试数: 3", result.StandardOutput);
            Assert.Contains("通过: 3", result.StandardOutput);
            Assert.Contains("失败: 0", result.StandardOutput);
        }

        var brokenDir = CopyDirectory(projectDir, CreateSubDir("a02-broken"));
        var testFile = Path.Combine(brokenDir, "tests", "test_main.old8");
        var testSource = File.ReadAllText(testFile).Replace(
            "Assert.Equal(\"ok\", health[\"status\"])",
            "Assert.Equal(\"broken\", health[\"status\"])",
            StringComparison.Ordinal);
        File.WriteAllText(testFile, testSource);

        foreach (var args in new[]
                 {
                     new[] { "run", "test" },
                     new[] { "run", "test-il" },
                     new[] { "run", "test-vm" }
                 })
        {
            var failed = await _harness.RunAsync(brokenDir, args);
            Assert.NotEqual(0, failed.ExitCode);
            Assert.Contains("失败: 1", failed.StandardOutput);
        }

        var legacyDir = CopyDirectory(
            ResourceLocator.ResolveTestFile("Integration/LegacyWebApiProject"),
            Path.Combine(CreateSubDir("a02-legacy"), "LegacyApi"));

        foreach (var args in new[]
                 {
                     new[] { "-f", "tests/test_main.old8" },
                     new[] { "-il", "tests/test_main.old8" },
                     new[] { "-vm", "tests/test_main.old8" }
                 })
        {
            var result = await _harness.RunAsync(legacyDir, args);
            Assert.True(result.ExitCode == 0, $"旧模板 {string.Join(' ', args)} 失败:\n{result.StandardOutput}\n{result.StandardError}");
            Assert.Contains("总测试数: 3", result.StandardOutput);
            Assert.Contains("通过: 3", result.StandardOutput);
        }

        var legacyPort = WebApiHttpServer.FindAvailableLoopbackPort();
        await _harness.WithListeningServerAsync(
            legacyDir,
            _ => ["run", "start"],
            async (port, _) =>
            {
                await AssertProjectEndpointsAsync(port);
                return true;
            },
            envForPort: port => new Dictionary<string, string?> { ["OLD8_WEB_PORT"] = port.ToString() });
    }

    [Fact]
    public async Task A03_DirectAndScriptModesDispatchToRequestedBackend()
    {
        var workDir = CreateSubDir("a03-modes");
        var generated = await GenerateProjectAsync(workDir, "ModesApi", withTests: true);
        var projectDir = generated.ProjectDir;

        var launches = new (string[] Args, string? ExpectedMarker, string? ForbiddenMarker)[]
        {
            (["-f", "src/main.old8"], null, null),
            (["-il", "src/main.old8"], IlMarker, VmMarker),
            (["-c", "src/main.old8"], IlMarker, VmMarker),
            (["-vm", "src/main.old8"], VmMarker, IlMarker),
            (["run", "start"], null, null),
            (["run", "start-il"], IlMarker, VmMarker),
            (["run", "start-vm"], VmMarker, IlMarker),
            (["run", "dev"], null, null),
            (["run", "dev-il"], IlMarker, VmMarker),
            (["run", "dev-vm"], VmMarker, IlMarker),
            (["run", "prod"], null, null),
            (["run", "prod-il"], IlMarker, VmMarker),
            (["run", "prod-vm"], VmMarker, IlMarker)
        };

        foreach (var (args, expectedMarker, forbiddenMarker) in launches)
        {
            await AssertListeningModeAsync(projectDir, args, expectedMarker, forbiddenMarker);
        }

        foreach (var (args, expectedMarker) in new (string[], string?)[]
                 {
                     (["run", "test"], null),
                     (["run", "test-il"], IlMarker),
                     (["run", "test-vm"], VmMarker)
                 })
        {
            var result = await _harness.RunAsync(projectDir, args);
            Assert.True(result.ExitCode == 0, $"{string.Join(' ', args)} 失败:\n{result.StandardOutput}\n{result.StandardError}");
            Assert.Contains("总测试数: 3", result.StandardOutput);
            if (expectedMarker is not null)
            {
                Assert.Contains(expectedMarker, result.StandardOutput);
            }
            else
            {
                Assert.DoesNotContain(IlMarker, result.StandardOutput);
                Assert.DoesNotContain(VmMarker, result.StandardOutput);
            }
        }

        await SetProjectRuntimeAsync(projectDir, "vm");
        await AssertListeningModeAsync(projectDir, ["run", "start"], VmMarker, IlMarker);
        await AssertListeningModeAsync(projectDir, ["run", "start-il"], IlMarker, VmMarker);
        var defaultVmTest = await _harness.RunAsync(projectDir, ["run", "test"]);
        Assert.True(defaultVmTest.ExitCode == 0, defaultVmTest.StandardOutput + defaultVmTest.StandardError);
        Assert.Contains("总测试数: 3", defaultVmTest.StandardOutput);
        Assert.Contains(VmMarker, defaultVmTest.StandardOutput);

        await SetProjectRuntimeAsync(projectDir, "il");
        await AssertListeningModeAsync(projectDir, ["run", "start"], IlMarker, VmMarker);
        var defaultIlTest = await _harness.RunAsync(projectDir, ["run", "test"]);
        Assert.True(defaultIlTest.ExitCode == 0, defaultIlTest.StandardOutput + defaultIlTest.StandardError);
        Assert.Contains("总测试数: 3", defaultIlTest.StandardOutput);
        Assert.Contains(IlMarker, defaultIlTest.StandardOutput);
    }

    [Fact]
    public async Task A04_EnvironmentPrecedenceAndFallback_AllModes()
    {
        foreach (var mode in new[] { "-f", "-il", "-vm" })
        {
            await RunPrecedenceChainAsync(mode);
        }
    }

    [Fact]
    public async Task A04_InvalidAndOccupiedPortsFailWithoutResidue_AllModes()
    {
        var workDir = CreateSubDir("a04-invalid");
        var generated = await GenerateProjectAsync(workDir, "InvalidPortApi", withTests: false);
        var projectDir = generated.ProjectDir;

        foreach (var mode in new[] { "-f", "-il", "-vm" })
        {
            foreach (var badValue in new[] { "abc", "0", "65536" })
            {
                var result = await _harness.RunAsync(
                    projectDir,
                    [mode, "src/main.old8"],
                    envOverrides: new Dictionary<string, string?> { ["OLD8_WEB_PORT"] = badValue },
                    timeout: TimeSpan.FromSeconds(20));
                Assert.NotEqual(0, result.ExitCode);
            }

            var occupiedPort = WebApiHttpServer.FindAvailableLoopbackPort();
            var blocker = new TcpListener(IPAddress.Loopback, occupiedPort);
            blocker.Start();
            try
            {
                var occupied = await _harness.RunAsync(
                    projectDir,
                    [mode, "src/main.old8"],
                    envOverrides: new Dictionary<string, string?> { ["OLD8_WEB_PORT"] = occupiedPort.ToString() },
                    timeout: TimeSpan.FromSeconds(20));
                Assert.NotEqual(0, occupied.ExitCode);
            }
            finally
            {
                blocker.Stop();
            }

            await AssertNotListeningAsync(occupiedPort);
            var rebound = await _harness.StartListeningAtAsync(
                projectDir,
                [mode, "src/main.old8"],
                occupiedPort,
                new Dictionary<string, string?> { ["OLD8_WEB_PORT"] = occupiedPort.ToString() });
            try
            {
                await AssertProjectEndpointsAsync(occupiedPort);
                await rebound.SendInterruptAsync();
                var exit = await rebound.WaitForExitAsync(TimeSpan.FromSeconds(15));
                Assert.True(exit.ExitCode == 0, exit.StandardOutput + "\n" + exit.StandardError);
            }
            finally
            {
                await rebound.DisposeAsync();
            }
        }
    }

    private async Task RunPrecedenceChainAsync(string mode)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await RunPrecedenceChainAttemptAsync(mode);
                return;
            }
            catch (PortConflictException) when (attempt < 3)
            {
                // 仅确认监听端口冲突时换一组端口重试。
            }
        }
    }

    private async Task RunPrecedenceChainAttemptAsync(string mode)
    {
        var workDir = CreateSubDir($"a04-{mode.TrimStart('-')}-{Guid.NewGuid():N}");
        var ports = new HashSet<int>();
        int NextPort()
        {
            while (true)
            {
                var candidate = WebApiHttpServer.FindAvailableLoopbackPort();
                if (ports.Add(candidate))
                {
                    return candidate;
                }
            }
        }

        var generatedPort = NextPort();
        var filePort = NextPort();
        var envFilePort = NextPort();
        var projectPort = NextPort();
        var systemPort = NextPort();

        var withTests = await _harness.RunAsync(
            workDir,
            ["new", "webapi", "-n", "EnvApi", "--port", generatedPort.ToString()]);
        Assert.True(withTests.ExitCode == 0, withTests.StandardOutput + withTests.StandardError);
        var projectDir = Path.Combine(workDir, "EnvApi");
        var mainPath = Path.Combine(projectDir, "src", "main.old8");
        var mainSource = File.ReadAllText(mainPath);
        Assert.Contains($"portRaw <- \"{generatedPort}\"", mainSource);

        var genericEnvPath = Path.Combine(projectDir, ".old8env");
        File.WriteAllText(genericEnvPath, $"OLD8_WEB_PORT={filePort}\n");
        var environmentEnvPath = Path.Combine(projectDir, ".old8env.development");
        File.WriteAllText(environmentEnvPath, $"DEBUG=true\nOLD8_WEB_PORT={envFilePort}\n");
        var packagePath = Path.Combine(projectDir, "o8package.json");
        SetProjectEnvironmentVariable(packagePath, "OLD8_WEB_PORT", projectPort.ToString());

        var args = new[] { mode, "src/main.old8" };
        var allPorts = new[] { generatedPort, filePort, envFilePort, projectPort, systemPort };

        // 系统变量最高，覆盖其余四层。
        await VerifyConfiguredServerAsync(
            projectDir,
            args,
            systemPort,
            allPorts.Where(p => p != systemPort).ToArray(),
            new Dictionary<string, string?> { ["OLD8_WEB_PORT"] = systemPort.ToString() });

        // 移除系统变量后由项目环境段接管。
        RemoveProjectEnvironmentVariable(packagePath, "OLD8_WEB_PORT");
        SetProjectEnvironmentVariable(packagePath, "OLD8_WEB_PORT", projectPort.ToString());
        await VerifyConfiguredServerAsync(
            projectDir,
            args,
            projectPort,
            allPorts.Where(p => p != projectPort).ToArray(),
            envOverrides: null);

        // 移除项目环境段后由环境文件接管。
        RemoveProjectEnvironmentVariable(packagePath, "OLD8_WEB_PORT");
        await VerifyConfiguredServerAsync(
            projectDir,
            args,
            envFilePort,
            allPorts.Where(p => p != envFilePort).ToArray(),
            envOverrides: null);

        // 环境文件无端口时由通用 .old8env 接管。
        File.WriteAllText(environmentEnvPath, "DEBUG=true\nLOG_LEVEL=debug\n");
        await VerifyConfiguredServerAsync(
            projectDir,
            args,
            filePort,
            allPorts.Where(p => p != filePort).ToArray(),
            envOverrides: null);

        // 移除通用文件后回退入口内置值。
        File.Delete(genericEnvPath);
        await VerifyConfiguredServerAsync(
            projectDir,
            args,
            generatedPort,
            allPorts.Where(p => p != generatedPort).ToArray(),
            envOverrides: null);

        // 系统变量为空字符串同样回退入口内置值。
        await VerifyConfiguredServerAsync(
            projectDir,
            args,
            generatedPort,
            allPorts.Where(p => p != generatedPort).ToArray(),
            new Dictionary<string, string?> { ["OLD8_WEB_PORT"] = "" });
    }

    private async Task AssertListeningModeAsync(
        string projectDir,
        string[] args,
        string? expectedMarker,
        string? forbiddenMarker,
        Func<int, IReadOnlyDictionary<string, string?>?>? envForPort = null)
    {
        await _harness.WithListeningServerAsync(
            projectDir,
            port => args,
            async (port, process) =>
            {
                await AssertProjectEndpointsAsync(port);

                await process.SendInterruptAsync();
                var exit = await process.WaitForExitAsync(TimeSpan.FromSeconds(15));
                Assert.True(exit.ExitCode == 0,
                    $"进程未优雅退出（{exit.ExitCode}）:\nSTDOUT:\n{exit.StandardOutput}\nSTDERR:\n{exit.StandardError}");
                if (expectedMarker is not null)
                {
                    Assert.Contains(expectedMarker, exit.StandardOutput);
                }
                else
                {
                    Assert.DoesNotContain(IlMarker, exit.StandardOutput);
                    Assert.DoesNotContain(VmMarker, exit.StandardOutput);
                }

                if (forbiddenMarker is not null)
                {
                    Assert.DoesNotContain(forbiddenMarker, exit.StandardOutput);
                }

                return true;
            },
            envForPort: envForPort,
            preparePort: port => WebApiCliHarness.RewriteGeneratedPort(projectDir, port));
    }

    private async Task VerifyConfiguredServerAsync(
        string projectDir,
        string[] args,
        int expectedPort,
        IReadOnlyCollection<int> otherPorts,
        IReadOnlyDictionary<string, string?>? envOverrides)
    {
        var process = await _harness.StartListeningAtAsync(projectDir, args, expectedPort, envOverrides);
        try
        {
            await AssertProjectEndpointsAsync(expectedPort);
            foreach (var other in otherPorts)
            {
                await AssertNotListeningAsync(other);
            }

            await process.SendInterruptAsync();
            var exit = await process.WaitForExitAsync(TimeSpan.FromSeconds(15));
            Assert.True(exit.ExitCode == 0,
                $"配置端口 {expectedPort} 的服务未优雅退出（{exit.ExitCode}）:\nSTDOUT:\n{exit.StandardOutput}\nSTDERR:\n{exit.StandardError}");
        }
        finally
        {
            await process.DisposeAsync();
        }
    }

    private static async Task AssertProjectEndpointsAsync(int port)
    {
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false })
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        var baseUri = $"http://127.0.0.1:{port}";

        var root = await http.GetAsync($"{baseUri}/");
        Assert.Equal(HttpStatusCode.OK, root.StatusCode);
        Assert.Equal("text/plain", root.Content.Headers.ContentType?.MediaType);
        Assert.Equal("Hello, Old8Lang!", await root.Content.ReadAsStringAsync());

        var health = await http.GetAsync($"{baseUri}/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("application/json", health.Content.Headers.ContentType?.MediaType);
        using (var doc = JsonDocument.Parse(await health.Content.ReadAsStringAsync()))
        {
            Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
        }

        var hello = await http.GetAsync($"{baseUri}/api/hello");
        Assert.Equal(HttpStatusCode.OK, hello.StatusCode);
        using (var doc = JsonDocument.Parse(await hello.Content.ReadAsStringAsync()))
        {
            Assert.Equal("Hello, Old8Lang!", doc.RootElement.GetProperty("message").GetString());
        }

        var echo = await http.PostAsync(
            $"{baseUri}/api/echo",
            new StringContent("""{"value":42}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, echo.StatusCode);
        using (var doc = JsonDocument.Parse(await echo.Content.ReadAsStringAsync()))
        {
            Assert.Equal(42, doc.RootElement.GetProperty("value").GetInt32());
        }
    }

    private static async Task AssertNotListeningAsync(int port)
    {
        using var tcp = new TcpClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
        try
        {
            await tcp.ConnectAsync(IPAddress.Loopback, port, cts.Token);
            Assert.Fail($"端口 {port} 不应处于监听状态。");
        }
        catch (SocketException)
        {
            // 未监听：连接被拒绝。
        }
        catch (OperationCanceledException)
        {
            // 超时同样视为未就绪。
        }
    }

    private async Task<(string ProjectDir, int Port)> GenerateProjectAsync(
        string workDir,
        string name,
        bool withTests)
    {
        var port = WebApiHttpServer.FindAvailableLoopbackPort();
        var args = new List<string> { "new", "webapi", "-n", name, "--port", port.ToString() };
        if (withTests)
        {
            args.Add("--tests");
        }

        var result = await _harness.RunAsync(workDir, args);
        Assert.True(result.ExitCode == 0, result.StandardOutput + result.StandardError);
        return (Path.Combine(workDir, name), port);
    }

    private static async Task SetProjectRuntimeAsync(string projectDir, string runtime)
    {
        var packagePath = Path.Combine(projectDir, "o8package.json");
        var root = JsonNode.Parse(await File.ReadAllTextAsync(packagePath))!.AsObject();
        root["old8lang"]!["runtime"] = runtime;
        await File.WriteAllTextAsync(
            packagePath,
            root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void SetProjectEnvironmentVariable(string packagePath, string key, string value)
    {
        var root = JsonNode.Parse(File.ReadAllText(packagePath))!.AsObject();
        var old8Lang = root["old8lang"]!.AsObject();
        var environments = old8Lang["environments"]!.AsObject();
        var development = environments["development"]!.AsObject();
        if (development["env"] is not JsonObject env)
        {
            env = new JsonObject();
            development["env"] = env;
        }

        env[key] = value;
        File.WriteAllText(packagePath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void RemoveProjectEnvironmentVariable(string packagePath, string key)
    {
        var root = JsonNode.Parse(File.ReadAllText(packagePath))!.AsObject();
        if (root["old8lang"]?["environments"]?["development"]?["env"] is JsonObject env)
        {
            env.Remove(key);
            if (env.Count == 0)
            {
                root["old8lang"]!["environments"]!["development"]!.AsObject().Remove("env");
            }

            File.WriteAllText(packagePath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    private static string CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        return destination;
    }

    private string CreateSubDir(string name)
    {
        var path = Path.Combine(_tempDir, name);
        Directory.CreateDirectory(path);
        return path;
    }
}
