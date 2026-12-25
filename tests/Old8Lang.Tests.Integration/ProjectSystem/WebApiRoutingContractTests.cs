using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// 三模式 HTTP 验收：五种方法、路径参数、查询参数、请求头、自定义响应与响应头校验
/// </summary>
[Trait("Category", "PerformanceSmoke")]
public sealed class WebApiRoutingContractTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"old8_webapi_routing_{Guid.NewGuid():N}");
    private readonly WebApiCliHarness _harness;

    public WebApiRoutingContractTests()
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
    public async Task RoutingRequestAndResponse_AcrossModes(string mode)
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
                Assert.Contains("late-user=INVALID_OPERATION_ERROR", process.Stdout);
                Assert.Contains("bad-segment=ARGUMENT_ERROR", process.Stdout);

                using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, UseCookies = false });
                http.BaseAddress = new Uri($"http://127.0.0.1:{port}");
                await VerifyRequestsAsync(http);
                await VerifyResponsesAsync(http);
                return true;
            },
            readyTimeout: TimeSpan.FromSeconds(25));
    }

    private static async Task VerifyRequestsAsync(HttpClient http)
    {
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/users/a%2Fb%20c?page=3&page=4&name=%E4%B8%AD+x&empty="))
        {
            request.Headers.Add("X-Token", "abc");
            var info = JsonNode.Parse(await (await http.SendAsync(request)).Content.ReadAsStringAsync());
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""
                {
                  "id": "a/b c", "path": "/users/a%2Fb%20c", "page": "3", "name": "中 x", "empty": "",
                  "missing": true, "upper": true, "token": "abc", "noHeader": true
                }
                """), info), info?.ToJsonString());
        }

        Assert.Equal("me", await http.GetStringAsync("/users/me"));
        Assert.Equal("值", await http.GetStringAsync("/中 文/值"));
        Assert.Equal("PUT 5 body", await SendTextAsync(http, HttpMethod.Put, "/users/5", "body"));
        Assert.Equal("PATCH 5 body", await SendTextAsync(http, HttpMethod.Patch, "/users/5", "body"));
        Assert.Equal("DELETE me ", await SendTextAsync(http, HttpMethod.Delete, "/users/me", null));

        var notAllowed = await http.PostAsync("/users/me", new StringContent("x"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, notAllowed.StatusCode);
        Assert.Equal(["DELETE", "GET", "PATCH", "PUT"], notAllowed.Content.Headers.Allow.Order(StringComparer.Ordinal));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/users/")).StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, (await http.GetAsync("/undeclared")).StatusCode);
    }

    private static async Task VerifyResponsesAsync(HttpClient http)
    {
        var created = await http.GetAsync("/created");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("/users/7", created.Headers.Location?.ToString());
        Assert.Equal(["a=1; Path=/; HttpOnly", "b=2"], created.Headers.GetValues("Set-Cookie"));
        Assert.Equal("""{"id":7}""", await created.Content.ReadAsStringAsync());

        var unauthorized = await http.GetAsync("/login");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal("Basic realm=\"x\"", unauthorized.Headers.WwwAuthenticate.ToString());
        Assert.Equal("text/html", unauthorized.Content.Headers.ContentType?.ToString());

        var empty = await http.GetAsync("/empty");
        Assert.Equal(HttpStatusCode.Accepted, empty.StatusCode);
        Assert.Empty(await empty.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await http.GetAsync("/no-content")).StatusCode);

        using var rejected = JsonDocument.Parse(await http.GetStringAsync("/invalid"));
        foreach (var item in rejected.RootElement.EnumerateObject())
        {
            Assert.True(item.Value.GetString() == "ARGUMENT_ERROR", $"{item.Name}: {item.Value}");
        }

        Assert.Equal(15, rejected.RootElement.EnumerateObject().Count());

        var uncaught = await http.GetAsync("/invalid-uncaught");
        Assert.Equal(HttpStatusCode.InternalServerError, uncaught.StatusCode);
        Assert.False(uncaught.Headers.Contains("X-Injected"));
        Assert.Equal("me", await http.GetStringAsync("/users/me"));
    }

    private static async Task<string> SendTextAsync(HttpClient http, HttpMethod method, string uri, string? body)
    {
        using var request = new HttpRequestMessage(method, uri);
        request.Content = body is null ? null : new StringContent(body, Encoding.UTF8);
        var response = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static string BuildScript(int port) => $$"""
        import "Net"
        app <- Net.WebApiServer()

        func CodeOf(action) {
            try {
                action()
                return "accepted"
            } catch e {
                return e.ErrorCode
            }
        }

        func Echo(r) {
            return r.Method + " " + r.Param("id") + " " + r.Body
        }

        app.Get("/health", (r) -> { return "ok" })
        app.Get("/users/{id}", (r) -> {
            return {
                "id": r.Param("id"), "path": r.Path, "page": r.Query("page") ?? "1",
                "name": r.Query("name"), "empty": r.Query("empty"),
                "missing": r.Query("missing") == null, "upper": r.Query("PAGE") == null,
                "token": r.Header("x-TOKEN"), "noHeader": r.Header("X-None") == null
            }
        })
        app.Get("/users/me", (r) -> { return "me" })
        app.Put("/users/{id}", Echo)
        app.Patch("/users/{id}", Echo)
        app.Delete("/users/{id}", Echo)
        app.Get("/中 文/{名}", (r) -> { return r.Param("名") })
        app.Get("/undeclared", (r) -> { return r.Param("id") })

        app.Get("/created", (r) -> {
            return Net.WebApiResponse(201, {"id": 7}, {"Location": "/users/7", "Set-Cookie": ["a=1; Path=/; HttpOnly", "b=2"]})
        })
        app.Get("/login", (r) -> {
            return Net.WebApiResponse(401, "no", {"WWW-Authenticate": "Basic realm=\"x\"", "content-type": "text/html"})
        })
        app.Get("/empty", (r) -> { return Net.WebApiResponse(202) })
        app.Get("/no-content", (r) -> { return Net.WebApiResponse(204, null) })
        app.Get("/invalid", (r) -> {
            return {
                "status-199": CodeOf(() -> { Net.WebApiResponse(199) }),
                "status-600": CodeOf(() -> { Net.WebApiResponse(600) }),
                "204-body": CodeOf(() -> { Net.WebApiResponse(204, "x") }),
                "304-body": CodeOf(() -> { Net.WebApiResponse(304, {"a": 1}) }),
                "value-crlf": CodeOf(() -> { Net.WebApiResponse(200, "x", {"X-A": "a\r\nX-Injected: 1"}) }),
                "value-tab": CodeOf(() -> { Net.WebApiResponse(200, "x", {"X-A": "a\tb"}) }),
                "value-unicode": CodeOf(() -> { Net.WebApiResponse(200, "x", {"X-A": "中"}) }),
                "list-crlf": CodeOf(() -> { Net.WebApiResponse(200, "x", {"Set-Cookie": ["a=1", "b\n"]}) }),
                "value-number": CodeOf(() -> { Net.WebApiResponse(200, "x", {"X-A": 1}) }),
                "name-space": CodeOf(() -> { Net.WebApiResponse(200, "x", {"X A": "1"}) }),
                "name-crlf": CodeOf(() -> { Net.WebApiResponse(200, "x", {"X\r\nB": "1"}) }),
                "length": CodeOf(() -> { Net.WebApiResponse(200, "x", {"content-length": "1"}) }),
                "transfer": CodeOf(() -> { Net.WebApiResponse(200, "x", {"Transfer-Encoding": "chunked"}) }),
                "headers-type": CodeOf(() -> { Net.WebApiResponse(200, "x", "X-A: 1") }),
                "body-function": CodeOf(() -> { Net.WebApiResponse(200, () -> { return 1 }) })
            }
        })
        app.Get("/invalid-uncaught", (r) -> {
            return Net.WebApiResponse(200, "x", {"X-A": "a\r\nX-Injected: 1"})
        })

        PrintLine("late-user=" + CodeOf(() -> { app.Get("/users/{other}", Echo) }))
        PrintLine("bad-segment=" + CodeOf(() -> { app.Get("/user-{id}", Echo) }))
        app.Run("127.0.0.1", {{port}})
        """;
}
