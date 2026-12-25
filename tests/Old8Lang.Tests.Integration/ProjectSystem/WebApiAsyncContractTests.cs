using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Old8Lang.NetLib;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// 三模式 HTTP 验收：异步处理器与中间件的结果、逐个处理，以及停止时限
/// </summary>
[Trait("Category", "PerformanceSmoke")]
public sealed class WebApiAsyncContractTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"old8_webapi_async_{Guid.NewGuid():N}");
    private readonly WebApiCliHarness _harness;

    public WebApiAsyncContractTests()
    {
        var templatesHome = Path.Combine(_tempDir, ".templates-home");
        Directory.CreateDirectory(templatesHome);
        _harness = new WebApiCliHarness(templatesHome);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException)
        {
            // 忽略临时目录清理错误。
        }
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public async Task AsyncCallbacks_MatchSyncResults_AndRequestsNeverOverlap(string mode)
    {
        await _harness.WithListeningServerAsync(
            _tempDir,
            port => WriteServer(mode, port),
            async (port, _) =>
            {
                using var http = CreateClient(port);
                await AssertResponse(http, "/text", 200, "async");
                await AssertResponse(http, "/json", 200, """{"v":3}""");
                await AssertResponse(http, "/returns-task", 200, "from task");
                await AssertResponse(http, "/custom", 201, "created");
                await AssertResponse(http, "/nothing", 204, "");
                await AssertResponse(http, "/text?deny=1", 401, "denied");
                await AssertResponse(http, "/throw", 500, """{"error":"Internal Server Error"}""");
                await AssertResponse(http, "/cycle", 500, """{"error":"Internal Server Error"}""");
                Assert.Equal(415, (int)(await http.GetAsync("/body")).StatusCode);

                // 处理器在等待前后各改一次计数；只要有两个请求同时执行，就会观察到大于 1 的值。
                var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => http.GetStringAsync("/tracked")));
                Assert.All(responses, body => Assert.Equal("1", body));
                Assert.Equal("20,1", await http.GetStringAsync("/tracked-summary"));
                return true;
            },
            readyTimeout: TimeSpan.FromSeconds(25));
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public async Task Stop_LetsRunningHandlerFinish_AndLimitsEndlessOnes(string mode)
    {
        // 信号到达时处理器仍在等待：正常返回后退出。
        await RunUntilStopped(mode, "/slow", async (process, request) =>
        {
            await process.SendInterruptAsync();
            var response = await request;
            Assert.Equal("slow done", await response.Content.ReadAsStringAsync());
        });

        // 处理器内部停止服务：当前请求正常返回。
        await RunUntilStopped(mode, "/stop", async (_, request) =>
            Assert.Equal("stopping", await (await request).Content.ReadAsStringAsync()));

        // 永不结束的处理器：时限到达后返回 503，进程正常退出并给出警告。
        var stopwatch = Stopwatch.StartNew();
        var exit = await RunUntilStopped(mode, "/endless", async (process, request) =>
        {
            await process.SendInterruptAsync();
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await request).StatusCode);
        });
        Assert.True(stopwatch.Elapsed >= WebApiHttpServer.StopGracePeriod - TimeSpan.FromSeconds(1), "时限过早结束");
        Assert.Contains("/endless", exit.StandardError);
    }

    /// <summary>
    /// 端口被真实占用时夹具必须报告冲突，且监听完成前不得连接；释放后同一端口可正常启动。
    /// </summary>
    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public async Task Harness_OccupiedPort_ReportsConflictWithoutConnectingThenRecovers(string mode)
    {
        using var occupant = new TcpListener(IPAddress.Loopback, 0);
        occupant.Start();
        var port = ((IPEndPoint)occupant.LocalEndpoint).Port;
        var args = WriteServer(mode, port);

        var conflict = await Assert.ThrowsAsync<PortConflictException>(() =>
            _harness.StartListeningAtAsync(_tempDir, args, port, readyTimeout: TimeSpan.FromSeconds(25)));
        Assert.Contains("Address already in use", conflict.Message, StringComparison.OrdinalIgnoreCase);
        AssertNeverConnected(occupant);

        occupant.Stop();
        await using var process = await _harness.StartListeningAtAsync(
            _tempDir, args, port, readyTimeout: TimeSpan.FromSeconds(25));
        using var http = CreateClient(port);
        await AssertResponse(http, "/text", 200, "async");
        await process.SendInterruptAsync();
        var exit = await process.WaitForExitAsync(TimeSpan.FromSeconds(12));
        Assert.True(exit.ExitCode == 0, exit.StandardOutput + exit.StandardError);
    }

    /// <summary>
    /// 其他端口的启动消息不算就绪；非端口冲突的启动失败不得归为冲突，否则会被换端口重试掩盖。
    /// </summary>
    [Fact]
    public async Task Harness_OtherPortMessageAndOtherStartFailure_AreNotReadyOrConflict()
    {
        using var occupant = new TcpListener(IPAddress.Loopback, 0);
        occupant.Start();
        var port = ((IPEndPoint)occupant.LocalEndpoint).Port;
        var otherPortMessage = $"WebApiServer listening on http://127.0.0.1:{port}0";
        File.WriteAllText(Path.Combine(_tempDir, "never-ready.old8"), $$"""
            PrintLine("{{otherPortMessage}}")
            Thread.Sleep(1000)
            throw "启动 HTTP 服务失败（端口可能已被占用或无监听权限）: Value cannot be null."
            """);

        var failure = await Assert.ThrowsAsync<ServerStartException>(() =>
            _harness.StartListeningAtAsync(
                _tempDir, ["-f", "never-ready.old8"], port, readyTimeout: TimeSpan.FromSeconds(25)));
        Assert.Contains(otherPortMessage, failure.Message);
        Assert.Contains("Value cannot be null", failure.Message);
        AssertNeverConnected(occupant);
    }

    private static void AssertNeverConnected(TcpListener occupant) =>
        Assert.False(
            occupant.Server.Poll(TimeSpan.FromMilliseconds(200), SelectMode.SelectRead),
            "服务尚未监听时夹具已发出连接，会触发 HttpListener 启动竞态。");

    private async Task<ServerExit> RunUntilStopped(
        string mode, string path, Func<RunningWebApiProcess, Task<HttpResponseMessage>, Task> stop)
    {
        var port = WebApiHttpServer.FindAvailableLoopbackPort();
        await using var process = await _harness.StartListeningAtAsync(
            _tempDir, WriteServer(mode, port), port, readyTimeout: TimeSpan.FromSeconds(25));
        using var http = CreateClient(port);
        var request = http.GetAsync(path);

        // 等到处理器确实开始执行再停止，不依赖固定延迟。
        while (!process.Stdout.Contains("entered " + path, StringComparison.Ordinal))
        {
            Assert.False(process.HasExited, process.Stderr);
            await Task.Yield();
        }

        await stop(process, request);
        var exit = await process.WaitForExitAsync(TimeSpan.FromSeconds(12));
        Assert.True(exit.ExitCode == 0, exit.StandardOutput + exit.StandardError);

        // 端口已释放，可以立即重新绑定。
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        Assert.True(listener.IsListening);
        return exit;
    }

    private static async Task AssertResponse(HttpClient http, string path, int status, string body)
    {
        var response = await http.GetAsync(path);
        Assert.Equal((path, status, body), (path, (int)response.StatusCode, await response.Content.ReadAsStringAsync()));
        Assert.Equal(["set before"], response.Headers.GetValues("X-After"));
    }

    private static HttpClient CreateClient(int port) => new(new SocketsHttpHandler { UseProxy = false })
    {
        BaseAddress = new Uri($"http://127.0.0.1:{port}"),
        Timeout = TimeSpan.FromSeconds(30)
    };

    private string[] WriteServer(string mode, int port)
    {
        File.WriteAllText(Path.Combine(_tempDir, "server.old8"), $$"""
            import "Net"
            app <- Net.WebApiServer()
            active <- 0
            highest <- 0
            handled <- 0

            async func Load(value) {
                await Task.Delay(2)
                return value
            }

            app.Before(async (r) -> {
                value <- await Load("set before")
                r.Set("value", value)
                if r.Query("deny") != null {
                    return Net.WebApiResponse(401, "denied")
                }
            })
            app.After(async (r, response) -> {
                await Task.Delay(1)
                response.SetHeader("X-After", r.Get("value"))
            })

            app.Get("/health", (r) -> { return "ok" })
            app.Get("/text", async (r) -> {
                value <- await Load("async")
                return value
            })
            app.Get("/json", async (r) -> {
                value <- await Load(3)
                return {"v": value}
            })
            app.Get("/returns-task", (r) -> Load("from task"))
            app.Get("/custom", async (r) -> {
                await Task.Delay(1)
                return Net.WebApiResponse(201, "created")
            })
            app.Get("/nothing", async (r) -> { await Task.Delay(1) })
            app.Get("/throw", async (r) -> {
                await Task.Delay(1)
                throw "secret"
            })
            app.Get("/cycle", async (r) -> {
                value <- {"a": 1}
                value["self"] <- value
                return value
            })
            app.Get("/body", async (r) -> {
                await Task.Delay(1)
                return r.Json()
            })
            app.Get("/tracked", async (r) -> {
                active <- active + 1
                if active > highest {
                    highest <- active
                }
                await Task.Delay(3)
                seen <- active
                active <- active - 1
                handled <- handled + 1
                return seen.ToStr()
            })
            app.Get("/tracked-summary", (r) -> { return handled.ToStr() + "," + highest.ToStr() })

            app.Get("/slow", async (r) -> {
                PrintLine("entered /slow")
                await Task.Delay(700)
                return "slow done"
            })
            app.Get("/stop", async (r) -> {
                PrintLine("entered /stop")
                app.Stop()
                await Task.Delay(50)
                return "stopping"
            })
            app.Get("/endless", async (r) -> {
                PrintLine("entered /endless")
                await Task.Delay(600000)
                return "never"
            })
            app.Run("127.0.0.1", {{port}})
            """);
        return [mode, "server.old8"];
    }
}
