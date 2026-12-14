using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Old8Lang.NetLib;
using Old8Lang.ProjectManagement.Templates;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.ProjectManagement;

/// <summary>
/// G6：WebAPI 官方模板生成、离线业务测试、真实 HTTP 请求、端口覆盖、回调异常隔离与端口释放测试
/// </summary>
[Collection("Sequential")]
public class WebApiTemplateEndToEndTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _templatesHome;

    public WebApiTemplateEndToEndTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"old8_webapi_e2e_{Guid.NewGuid():N}");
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
        catch
        {
            // 忽略临时目录清理错误
        }
    }

    [Fact]
    public void G6_RejectsOutOfRangePortArgument()
    {
        var workDir = CreateSubDir("port-invalid");
        Assert.Equal(1, RunApp(workDir, "new", "webapi", "-n", "Bad0", "--port", "0").ExitCode);
        Assert.Equal(1, RunApp(workDir, "new", "webapi", "-n", "Bad65536", "--port", "65536").ExitCode);
    }

    [Fact]
    public async Task G6_GeneratedWebApi_TestStartHttpContractAndPortOverride()
    {
        var workDir = CreateSubDir("hello-api-root");
        var defaultPort = WebApiHttpServer.FindAvailableLoopbackPort();

        // 1. 生成带测试的 webapi 项目
        var createRes = RunApp(workDir, "new", "webapi", "-n", "HelloApi", "--port", defaultPort.ToString(), "--tests");
        Assert.True(createRes.ExitCode == 0, createRes.Stdout + createRes.Stderr);
        var projectDir = Path.Combine(workDir, "HelloApi");
        Assert.Contains($"OLD8_WEB_PORT={defaultPort}", File.ReadAllText(Path.Combine(projectDir, ".old8env")));
        Assert.Contains($"127.0.0.1:{defaultPort}", File.ReadAllText(Path.Combine(projectDir, "requests.http")));

        // 2. 无需服务进程即可运行单元测试
        var testRes = RunApp(projectDir, "run", "test");
        Assert.True(testRes.ExitCode == 0, testRes.Stdout + testRes.Stderr);

        // 3. 启动真实 WebAPI 进程并验证全部 HTTP 契约
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        await RunServerProcessAsync(projectDir, defaultPort, envOverrides: null, async baseUri =>
        {
            // GET /
            var rootResp = await http.GetAsync($"{baseUri}/");
            Assert.Equal(HttpStatusCode.OK, rootResp.StatusCode);
            Assert.Equal("text/plain", rootResp.Content.Headers.ContentType?.MediaType);
            Assert.Equal("Hello, Old8Lang!", await rootResp.Content.ReadAsStringAsync());

            // GET /health
            var healthResp = await http.GetAsync($"{baseUri}/health?probe=1");
            Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);
            Assert.Equal("application/json", healthResp.Content.Headers.ContentType?.MediaType);
            using (var doc = JsonDocument.Parse(await healthResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
            }

            // GET /api/hello
            var helloResp = await http.GetAsync($"{baseUri}/api/hello");
            Assert.Equal(HttpStatusCode.OK, helloResp.StatusCode);
            using (var doc = JsonDocument.Parse(await helloResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal("Hello, Old8Lang!", doc.RootElement.GetProperty("message").GetString());
            }

            // POST /api/echo 合法 JSON 对象（含嵌套与数组）
            var echoPayload = """{"value":42,"nested":{"ok":true,"tags":["a","b"]}}""";
            var echoResp = await http.PostAsync($"{baseUri}/api/echo",
                new StringContent(echoPayload, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, echoResp.StatusCode);
            Assert.Equal("application/json", echoResp.Content.Headers.ContentType?.MediaType);
            using (var doc = JsonDocument.Parse(await echoResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal(42, doc.RootElement.GetProperty("value").GetInt32());
                Assert.True(doc.RootElement.GetProperty("nested").GetProperty("ok").GetBoolean());
                Assert.Equal("b", doc.RootElement.GetProperty("nested").GetProperty("tags")[1].GetString());
            }

            // 400：空正文、无效 JSON、非 JSON 对象
            var emptyEcho = await http.PostAsync($"{baseUri}/api/echo",
                new StringContent("", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, emptyEcho.StatusCode);

            var badJson = await http.PostAsync($"{baseUri}/api/echo",
                new StringContent("{broken", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);

            var arrayJson = await http.PostAsync($"{baseUri}/api/echo",
                new StringContent("[1,2,3]", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, arrayJson.StatusCode);

            // 415：非 JSON 媒体类型
            var wrongMedia = await http.PostAsync($"{baseUri}/api/echo",
                new StringContent("""{"value":1}""", Encoding.UTF8, "text/plain"));
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongMedia.StatusCode);

            // 404 & 405
            var notFound = await http.GetAsync($"{baseUri}/unknown");
            Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);

            var methodNotAllowed = await http.PostAsync($"{baseUri}/health", new StringContent(""));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, methodNotAllowed.StatusCode);
            Assert.Contains("GET", methodNotAllowed.Content.Headers.Allow);

            // 413：超过 1 MiB
            var bigBody = new string('a', 1024 * 1024 + 64);
            var tooLarge = await http.PostAsync($"{baseUri}/api/echo",
                new StringContent(bigBody, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
        });

        // 4. 环境变量 OLD8_WEB_PORT 覆盖端口并验证可运行
        var overridePort = WebApiHttpServer.FindAvailableLoopbackPort();
        await RunServerProcessAsync(
            projectDir,
            overridePort,
            envOverrides: new Dictionary<string, string> { ["OLD8_WEB_PORT"] = overridePort.ToString() },
            async baseUri =>
            {
                var health = await http.GetAsync($"{baseUri}/health");
                Assert.Equal(HttpStatusCode.OK, health.StatusCode);
            });
    }

    [Fact]
    public async Task G6_CallbackClosureState_ExceptionIsolation_204AndCycleDetection()
    {
        var workDir = CreateSubDir("callback-script");
        var port = WebApiHttpServer.FindAvailableLoopbackPort();
        var scriptPath = Path.Combine(workDir, "server.old8");

        File.WriteAllText(scriptPath, $$"""
            import "Net"

            counter <- 0
            app <- Net.WebApiServer()

            app.Get("/count", (req) -> {
                counter <- counter + 1
                return {"count": counter}
            })

            app.Get("/empty", (req) -> {
                return null
            })

            app.Get("/fail", (req) -> {
                throw "intentional script failure"
            })

            app.Get("/cycle", (req) -> {
                d <- {"name": "loop"}
                d["self"] <- d
                return d
            })

            app.Get("/stop", (req) -> {
                app.Stop()
                return {"stopping": true}
            })

            app.Run("127.0.0.1", {{port}})
            """);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        await RunScriptServerAsync(workDir, scriptPath, port, async baseUri =>
        {
            // 闭包状态累加
            using (var d1 = JsonDocument.Parse(await http.GetStringAsync($"{baseUri}/count")))
            {
                Assert.Equal(1, d1.RootElement.GetProperty("count").GetInt32());
            }

            // 抛异常返回 500 且不崩溃
            var failResp = await http.GetAsync($"{baseUri}/fail");
            Assert.Equal(HttpStatusCode.InternalServerError, failResp.StatusCode);

            // 循环引用返回 500 且不崩溃
            var cycleResp = await http.GetAsync($"{baseUri}/cycle");
            Assert.Equal(HttpStatusCode.InternalServerError, cycleResp.StatusCode);

            // 返回 null -> 204
            var emptyResp = await http.GetAsync($"{baseUri}/empty");
            Assert.Equal(HttpStatusCode.NoContent, emptyResp.StatusCode);

            // 异常之后下一次请求仍成功且闭包状态延续
            using (var d2 = JsonDocument.Parse(await http.GetStringAsync($"{baseUri}/count")))
            {
                Assert.Equal(2, d2.RootElement.GetProperty("count").GetInt32());
            }

            // 回调内调用 Stop() 正常返回并停止服务（不死锁）
            var stopResp = await http.GetAsync($"{baseUri}/stop");
            Assert.Equal(HttpStatusCode.OK, stopResp.StatusCode);
        }, expectGracefulExit: true);
    }

    private async Task RunServerProcessAsync(
        string projectDir,
        int port,
        IReadOnlyDictionary<string, string>? envOverrides,
        Func<string, Task> action)
    {
        await RunListeningProcessAsync(
            projectDir,
            ["run", "start"],
            port,
            envOverrides,
            action,
            expectGracefulExit: false);
    }

    private async Task RunScriptServerAsync(
        string workDir,
        string scriptPath,
        int port,
        Func<string, Task> action,
        bool expectGracefulExit)
    {
        await RunListeningProcessAsync(
            workDir,
            ["-f", scriptPath],
            port,
            envOverrides: null,
            action,
            expectGracefulExit);
    }

    private async Task RunListeningProcessAsync(
        string workingDir,
        string[] cliArgs,
        int port,
        IReadOnlyDictionary<string, string>? envOverrides,
        Func<string, Task> action,
        bool expectGracefulExit)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.Environment[TemplateStore.StoreHomeEnvVar] = _templatesHome;
        if (envOverrides is not null)
        {
            foreach (var (k, v) in envOverrides)
            {
                psi.Environment[k] = v;
            }
        }

        psi.ArgumentList.Add(BuildArtifactLocator.AppAssemblyPath);
        foreach (var arg in cliArgs)
        {
            psi.ArgumentList.Add(arg);
        }

        var readyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stdoutBuf = new StringBuilder();
        var stderrBuf = new StringBuilder();

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (stdoutBuf) stdoutBuf.AppendLine(e.Data);
            if (e.Data.Contains($"listening on http://127.0.0.1:{port}", StringComparison.OrdinalIgnoreCase))
            {
                readyTcs.TrySetResult(true);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (stderrBuf) stderrBuf.AppendLine(e.Data);
        };
        process.Exited += (_, _) => readyTcs.TrySetResult(false);

        Assert.True(process.Start(), "无法启动 Old8Lang.App 服务端进程");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            var readyTask = readyTcs.Task;
            var completed = await Task.WhenAny(readyTask, Task.Delay(TimeSpan.FromSeconds(15)));
            Assert.True(completed == readyTask && await readyTask,
                $"WebAPI 进程未在超时前就绪。\nSTDOUT:\n{stdoutBuf}\nSTDERR:\n{stderrBuf}");

            await action($"http://127.0.0.1:{port}");

            if (expectGracefulExit)
            {
                Assert.True(process.WaitForExit(10_000),
                    $"服务未在 Stop() 后优雅退出。\nSTDOUT:\n{stdoutBuf}\nSTDERR:\n{stderrBuf}");
                Assert.Equal(0, process.ExitCode);
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                process.WaitForExit(5_000);
            }
        }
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
