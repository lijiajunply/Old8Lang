using System.Net;
using System.Text.Json;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// 三模式 HTTP 验收：Before / After 的顺序、提前返回、出错、替换响应，以及请求之间的数据隔离
/// </summary>
[Trait("Category", "PerformanceSmoke")]
public sealed class WebApiMiddlewareContractTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"old8_webapi_middleware_{Guid.NewGuid():N}");
    private readonly WebApiCliHarness _harness;

    public WebApiMiddlewareContractTests()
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
    public async Task BeforeAndAfter_AcrossModes(string mode)
    {
        await _harness.WithListeningServerAsync(
            _tempDir,
            port =>
            {
                File.WriteAllText(Path.Combine(_tempDir, "server.old8"), BuildScript(port));
                return [mode, "server.old8"];
            },
            async (port, process) =>
            {
                Assert.Contains("rejected=ARGUMENT_ERROR,ARGUMENT_ERROR,ARGUMENT_ERROR", process.Stdout);
                using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
                http.BaseAddress = new Uri($"http://127.0.0.1:{port}");
                await VerifyAsync(http);
                return true;
            },
            readyTimeout: TimeSpan.FromSeconds(25));
    }

    private static async Task VerifyAsync(HttpClient http)
    {
        // 正常请求：Before 按注册顺序，After 按相反顺序。
        var ok = await http.GetAsync("/ok");
        Assert.Equal((HttpStatusCode.OK, "b1,b2,handler"), (ok.StatusCode, await ok.Content.ReadAsStringAsync()));
        Assert.Equal("a2,a1", Header(ok, "X-Order"));
        Assert.Equal("200", Header(ok, "X-Status"));

        // 提前返回：跳过后续 Before 与处理器，仍经过 After。
        var denied = await http.GetAsync("/ok?deny=1");
        Assert.Equal((HttpStatusCode.Unauthorized, "denied"), (denied.StatusCode, await denied.Content.ReadAsStringAsync()));
        Assert.Equal("a2,a1", Header(denied, "X-Order"));
        Assert.Equal("1", Header(denied, "X-Early"));

        // Before 与处理器出错：通用 500，同样经过 After，且不泄露内部信息。
        foreach (var path in new[] { "/ok?failBefore=1", "/throw" })
        {
            var failed = await http.GetAsync(path);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.Equal("a2,a1", Header(failed, "X-Order"));
            Assert.DoesNotContain("secret", await failed.Content.ReadAsStringAsync());
        }

        // Json() 的 4xx 语义不变。
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await http.PostAsync("/json", new StringContent("x"))).StatusCode);

        // After 返回非 null 时替换响应，后面的 After 看到替换后的响应。
        var replaced = await http.GetAsync("/ok?replace=1");
        Assert.Equal((HttpStatusCode.Accepted, "replaced"), (replaced.StatusCode, await replaced.Content.ReadAsStringAsync()));
        Assert.Equal("a1", Header(replaced, "X-Order"));

        // After 出错：500，不再执行其余 After。
        var afterFailed = await http.GetAsync("/ok?failAfter=1");
        Assert.Equal(HttpStatusCode.InternalServerError, afterFailed.StatusCode);
        Assert.Null(Header(afterFailed, "X-Order"));

        // 请求数据：字典、类实例可传递，且不会带到下一次请求。
        var stored = JsonDocument.Parse(await http.GetStringAsync("/data?user=alice")).RootElement;
        Assert.Equal(("alice", 7, 2), (stored.GetProperty("name").GetString(), stored.GetProperty("id").GetInt32(),
            stored.GetProperty("second").GetInt32()));
        var next = JsonDocument.Parse(await http.GetStringAsync("/data")).RootElement;
        Assert.Equal(JsonValueKind.Null, next.GetProperty("name").ValueKind);

        // 处理器反复返回同一个响应对象，After 的修改不累积。
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal("a2,a1", Header(await http.GetAsync("/shared"), "X-Order"));
        }

        // 未匹配到路由的请求不进入脚本。
        Assert.Null(Header(await http.GetAsync("/missing"), "X-Order"));
        Assert.Null(Header(await http.DeleteAsync("/ok"), "X-Order"));

        // 运行后不能再注册。
        Assert.Equal("INVALID_OPERATION_ERROR,INVALID_OPERATION_ERROR", await http.GetStringAsync("/late"));
        Assert.Equal("a2,a1", Header(await http.GetAsync("/ok"), "X-Order"));
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join("|", values) : null;

    private static string BuildScript(int port) => $$"""
        import "Net"
        class User {
            public Id:int <- 7
            private password <- "secret"
        }
        func CodeOf(action) {
            try {
                action()
                return "accepted"
            } catch e {
                return e.ErrorCode
            }
        }

        app <- Net.WebApiServer()
        shared <- Net.WebApiResponse(200, "shared")

        app.Before((r) -> {
            r.Set("order", "b1")
            if r.Query("deny") != null {
                return Net.WebApiResponse(401, "denied", {"X-Early": "1"})
            }
            if r.Query("failBefore") != null {
                throw "secret before"
            }
        })
        app.Before((r) -> {
            r.Set("order", r.Get("order") + ",b2")
            if r.Query("user") != null {
                r.Set("user", {"name": r.Query("user"), "list": {1, 2} })
                r.Set("entity", User())
            }
            return null
        })
        app.After((r, response) -> {
            order <- response.Header("x-order")
            if order == null {
                response.SetHeader("X-Order", "a1")
            } else {
                response.SetHeader("x-order", order + ",a1")
            }
        })
        app.After((r, response) -> {
            if r.Query("failAfter") != null {
                throw "secret after"
            }
            if r.Query("replace") != null {
                return Net.WebApiResponse(202, "replaced")
            }
            response.SetHeader("X-Order", "a2")
            response.SetHeader("X-Status", response.Status.ToStr())
            return null
        })

        app.Get("/health", (r) -> { return "ok" })
        app.Get("/ok", (r) -> { return r.Get("order") + ",handler" })
        app.Get("/throw", (r) -> { throw "secret handler" })
        app.Post("/json", (r) -> { return r.Json() })
        app.Get("/shared", (r) -> { return shared })
        app.Get("/data", (r) -> {
            user <- r.Get("user")
            if user == null {
                return {"name": null}
            }
            return {"name": user["name"], "id": r.Get("entity").Id, "second": user["list"][1]}
        })
        app.Get("/late", (r) -> {
            return CodeOf(() -> { app.Before((x) -> { return null }) }) + "," +
                CodeOf(() -> { app.After((x, y) -> { return null }) })
        })

        PrintLine("rejected=" + CodeOf(() -> { app.Before(1) }) + "," +
            CodeOf(() -> { app.Before((a, b) -> { return null }) }) + "," +
            CodeOf(() -> { app.After((a) -> { return null }) }))
        app.Run("127.0.0.1", {{port}})
        """;
}
