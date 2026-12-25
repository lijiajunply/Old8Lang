using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Old8Lang.NetLib;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// WebApiServer 注册入口与请求对象（API-MOD-305..309、317..322、324..327）的三模式契约：
/// 脚本启动回环服务，再用 WebApiClient 发出真实 HTTP 请求。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiWebApiRoundTripConformanceTests
{
    /// <summary>执行前才替换为空闲端口，避免端口在等待执行期间被占用。</summary>
    private const string PortPlaceholder = "18080";

    private static readonly string[] RoutingIds =
        ["API-MOD-317", "API-MOD-318", "API-MOD-319", "API-MOD-320", "API-MOD-321", "API-MOD-322"];

    private static readonly string[] ServerIds =
        ["API-MOD-305", "API-MOD-306", "API-MOD-307", "API-MOD-308", "API-MOD-309"];

    private static readonly string[] MiddlewareIds = ["API-MOD-324", "API-MOD-325", "API-MOD-326", "API-MOD-327"];

    // Started：监听完成前不能发出任何连接。HttpListener 在 Listen 之后、首次 Accept 之前收到连接时会以
    // ArgumentNullException 启动失败，并把已绑定的端口泄漏在本进程内。Run 检查“已在运行”与启动监听共用一把锁：
    // 主机名 ":" 必然非法，未启动时在创建套接字之前就被拒绝，报“服务已在运行中”则说明监听已经就绪。
    // Send：宿主异步方法在三模式中都返回任务，在同步函数内用 Result 等待。
    private const string Helpers = $$"""
        log <- {}
        func CodeOf(action):string {
            try {
                action()
                return "accepted"
            } catch e {
                return e.ErrorCode
            }
        }
        func Send(call) {
            return call().Result
        }
        func Started(app):bool {
            for i in [1~1000] {
                try {
                    app.Run(":", 1)
                } catch e {
                    if e.ToStr().Contains("服务已在运行中") { return true }
                }
                Thread.Sleep(5)
            }
            return false
        }
        func Drive(app, client, requests):int {
            if not Started(app) { return 1 }
            for i in [1~100] {
                try {
                    probe <- Send(() -> client.GetAsync("ready"))
                    if probe.StatusCode == 404 { break }
                } catch e {
                    Thread.Sleep(20)
                }
            }
            try {
                requests(client)
            } catch e {
                log.Add("FAILED " + e.ToStr())
            }
            app.Stop()
            return 0
        }
        func Exchange(app, client, requests) {
            driver <- Task.Run(() -> Drive(app, client, requests))
            app.Run("127.0.0.1", {{PortPlaceholder}})
            finished <- driver.Result
        }
        func Show() {
            for line in log { PrintLine(line) }
        }

        """;

    private const string ClientUrl = $"\"http://127.0.0.1:{PortPlaceholder}\"";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Create("API-MOD-WEB009-N1", RoutingIds, "normal", ScenarioKind.Normal, $$"""
            import Net
            {{Helpers}}
            app <- Net.WebApiServer()
            app.Put("/items/{id}", (r) -> { return r.Method + " " + r.Param("id") + " " + r.Body })
            app.Patch("/items/{id}", (r) -> { return r.Method + " " + r.Param("id") + " " + r.Body })
            app.Delete("/items/{id}", (r) -> { return r.Method + " " + r.Param("id") + " " + r.Query("force") + " " + r.Header("X-Token") })
            client <- Net.WebApiClient({{ClientUrl}})
            client.AddDefaultHeader("X-Token", "abc")
            Exchange(app, client, (c) -> {
                log.Add(Send(() -> c.PutAsync("items/5", {"k": 1})).Content)
                log.Add(Send(() -> c.PatchAsync("items/6", {"k": 2})).Content)
                log.Add(Send(() -> c.DeleteAsync("items/7?force=yes")).Content)
            })
            Show()
            """, "PUT 5 {\"k\":1}\nPATCH 6 {\"k\":2}\nDELETE 7 yes abc\n"),
        Create("API-MOD-WEB010-N1", RoutingIds, "import_alias_and_selective", ScenarioKind.Normal, $$"""
            import Net as N
            import { WebApiServer, WebApiClient } from Net
            {{Helpers}}
            func Serve(app, client) {
                app.Put("/a/{id}", (r) -> { return "put " + r.Param("id") })
                app.Patch("/a/{id}", (r) -> { return "patch " + r.Query("q") })
                app.Delete("/a/{id}", (r) -> { return "delete " + r.Header("X-Token") })
                client.AddDefaultHeader("X-Token", "t")
                Exchange(app, client, (c) -> {
                    log.Add(Send(() -> c.PutAsync("a/1", {"k": 1})).Content)
                    log.Add(Send(() -> c.PatchAsync("a/1?q=2", {"k": 1})).Content)
                    log.Add(Send(() -> c.DeleteAsync("a/1")).Content)
                })
            }
            Serve(N.WebApiServer(), N.WebApiClient({{ClientUrl}}))
            Serve(WebApiServer(), WebApiClient({{ClientUrl}}))
            Show()
            """, "put 1\npatch 2\ndelete t\nput 1\npatch 2\ndelete t\n"),
        Create("API-MOD-WEB011-N1", RoutingIds, "boundary", ScenarioKind.Boundary, $$"""
            import Net
            {{Helpers}}
            app <- Net.WebApiServer()
            app.Put("/items/{id}", (r) -> { return "[" + r.Param("id") + "][" + r.Body + "]" })
            app.Put("/items/me", (r) -> { return "fixed" })
            app.Delete("/items/{id}", (r) -> { return "[" + r.Body + "]" })
            app.Patch("/values", (r) -> {
                return "[" + r.Query("empty") + "][" + r.Query("same") + "][" + (r.Query("SAME") ?? "none") + "][" +
                    r.Header("x-TOKEN") + "][" + (r.Header("X-None") ?? "none") + "]"
            })
            client <- Net.WebApiClient({{ClientUrl}})
            client.AddDefaultHeader("X-Token", "abc")
            Exchange(app, client, (c) -> {
                log.Add(Send(() -> c.PutAsync("items/a%2Fb%20c")).Content)
                log.Add(Send(() -> c.PutAsync("items/me")).Content)
                log.Add(Send(() -> c.DeleteAsync("items/1")).Content)
                log.Add(Send(() -> c.PatchAsync("values?empty=&same=1&same=2")).Content)
                log.Add(Send(() -> c.PatchAsync("items/1")).StatusCode.ToStr())
            })
            Show()
            """, "[a/b c][]\nfixed\n[]\n[][1][none][abc][none]\n405\n"),
        Create("API-MOD-WEB012-N1", RoutingIds, "invalid_args_negative", ScenarioKind.Error, $$"""
            import Net
            {{Helpers}}
            app <- Net.WebApiServer()
            app.Put("/a/{id}", (r) -> { return "a" })
            app.Delete("/a/{id}", (r) -> { return "a" })
            app.Patch("/a/{id}", (r) -> { return "a" })
            PrintLine(CodeOf(() -> { app.Put("/a/{other}", (r) -> { return "b" }) }))
            PrintLine(CodeOf(() -> { app.Delete("/a/{other}", (r) -> { return "b" }) }))
            PrintLine(CodeOf(() -> { app.Patch("/a/{other}", (r) -> { return "b" }) }))
            PrintLine(CodeOf(() -> { app.Put("/a-{id}", (r) -> { return "b" }) }))
            PrintLine(CodeOf(() -> { app.Delete("/b", 1) }))
            PrintLine(CodeOf(() -> { app.Patch("/b", (x, y) -> { return "b" }) }))
            app.Get("/codes", (r) -> {
                return CodeOf(() -> { r.Param("id") }) + "," + CodeOf(() -> { r.Param() }) + "," +
                    CodeOf(() -> { r.Query() }) + "," + CodeOf(() -> { r.Header() })
            })
            Exchange(app, Net.WebApiClient({{ClientUrl}}), (c) -> {
                log.Add(Send(() -> c.GetAsync("codes")).Content)
            })
            Show()
            """, "INVALID_OPERATION_ERROR\nINVALID_OPERATION_ERROR\nINVALID_OPERATION_ERROR\n" +
                 "ARGUMENT_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\n" +
                 "ARGUMENT_ERROR,ARGUMENT_ERROR,ARGUMENT_ERROR,ARGUMENT_ERROR\n"),
        Create("API-MOD-WEB013-N1", MiddlewareIds, "normal", ScenarioKind.Normal, $$"""
            import Net
            {{Helpers}}
            app <- Net.WebApiServer()
            app.Before((r) -> { r.Set("order", "b1") })
            app.Before((r) -> { r.Set("order", r.Get("order") + ",b2") })
            app.After((r, response) -> { log.Add("a1 " + response.Status.ToStr()) })
            app.After((r, response) -> { log.Add("a2 " + r.Get("order")) })
            app.Get("/x", (r) -> { return r.Get("order") + ",handler" })
            Exchange(app, Net.WebApiClient({{ClientUrl}}), (c) -> {
                log.Add(Send(() -> c.GetAsync("x")).Content)
            })
            Show()
            """, "a2 b1,b2\na1 200\nb1,b2,handler\n"),
        Create("API-MOD-WEB014-N1", MiddlewareIds, "import_alias_and_selective", ScenarioKind.Normal, $$"""
            import Net as N
            import { WebApiServer, WebApiClient } from Net
            {{Helpers}}
            func Serve(app, client) {
                app.Before((r) -> { r.Set("name", "n") })
                app.After((r, response) -> { log.Add("after " + r.Get("name")) })
                app.Get("/x", (r) -> { return "handler " + r.Get("name") })
                Exchange(app, client, (c) -> { log.Add(Send(() -> c.GetAsync("x")).Content) })
            }
            Serve(N.WebApiServer(), N.WebApiClient({{ClientUrl}}))
            Serve(WebApiServer(), WebApiClient({{ClientUrl}}))
            Show()
            """, "after n\nhandler n\nafter n\nhandler n\n"),
        Create("API-MOD-WEB015-N1", MiddlewareIds, "boundary", ScenarioKind.Boundary, $$"""
            import Net
            {{Helpers}}
            app <- Net.WebApiServer()
            app.Before((r) -> {
                if r.Query("deny") != null { return Net.WebApiResponse(401, "denied") }
                if r.Query("keep") != null {
                    r.Set("value", "old")
                    r.Set("value", {"list": {1, 2} })
                    r.Set("empty", null)
                }
                return null
            })
            app.After((r, response) -> {
                log.Add("after " + response.Status.ToStr())
                if r.Query("replace") != null { return Net.WebApiResponse(202, "replaced") }
                return null
            })
            app.Get("/x", (r) -> {
                value <- r.Get("value")
                if value == null { return "missing" }
                return value["list"][1].ToStr() + (r.Get("empty") == null).ToStr()
            })
            Exchange(app, Net.WebApiClient({{ClientUrl}}), (c) -> {
                log.Add(Send(() -> c.GetAsync("x?keep=1")).Content)
                log.Add(Send(() -> c.GetAsync("x")).Content)
                log.Add(Send(() -> c.GetAsync("x?deny=1")).Content)
                log.Add(Send(() -> c.GetAsync("x?replace=1")).Content)
                log.Add(Send(() -> c.GetAsync("none")).StatusCode.ToStr())
            })
            Show()
            """, "after 200\n2true\nafter 200\nmissing\nafter 401\ndenied\nafter 200\nreplaced\n404\n"),
        Create("API-MOD-WEB016-N1", MiddlewareIds, "invalid_args_negative", ScenarioKind.Error, $$"""
            import Net
            {{Helpers}}
            app <- Net.WebApiServer()
            PrintLine(CodeOf(() -> { app.Before(1) }))
            PrintLine(CodeOf(() -> { app.Before((a, b) -> { return null }) }))
            PrintLine(CodeOf(() -> { app.After("x") }))
            PrintLine(CodeOf(() -> { app.After((a) -> { return null }) }))
            app.Get("/codes", (r) -> {
                return CodeOf(() -> { r.Set("a") }) + "," + CodeOf(() -> { r.Get() }) + "," +
                    CodeOf(() -> { app.Before((x) -> { return null }) }) + "," +
                    CodeOf(() -> { app.After((x, y) -> { return null }) })
            })
            Exchange(app, Net.WebApiClient({{ClientUrl}}), (c) -> {
                log.Add(Send(() -> c.GetAsync("codes")).Content)
            })
            Show()
            """, "ARGUMENT_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\n" +
                 "ARGUMENT_ERROR,ARGUMENT_ERROR,INVALID_OPERATION_ERROR,INVALID_OPERATION_ERROR\n"),
        Create("API-MOD-WEB017-N1", ["API-MOD-307", "API-MOD-308", "API-MOD-309"], "normal", ScenarioKind.Normal, $$"""
            import Net
            {{Helpers}}
            for n in [1~2] {
                app <- Net.WebApiServer()
                app.Get("/x", (r) -> { return "served" })
                Exchange(app, Net.WebApiClient({{ClientUrl}}), (c) -> { log.Add(Send(() -> c.GetAsync("x")).Content) })
                app.Dispose()
                log.Add("released")
            }
            Show()
            """, "served\nreleased\nserved\nreleased\n"),
        Create("API-MOD-WEB018-N1", ServerIds, "import_alias_and_selective", ScenarioKind.Normal, $$"""
            import Net as N
            import { WebApiServer, WebApiClient } from Net
            {{Helpers}}
            func Serve(app, client) {
                app.Get("/x", (r) -> { return "get" })
                app.Post("/x", (r) -> { return "post " + r.Body })
                Exchange(app, client, (c) -> {
                    log.Add(Send(() -> c.GetAsync("x")).Content)
                    log.Add(Send(() -> c.PostAsync("x", {"k": 1})).Content)
                })
                app.Dispose()
            }
            Serve(N.WebApiServer(), N.WebApiClient({{ClientUrl}}))
            Serve(WebApiServer(), WebApiClient({{ClientUrl}}))
            Show()
            """, "get\npost {\"k\":1}\nget\npost {\"k\":1}\n"),
        Create("API-MOD-WEB019-N1", ServerIds, "boundary", ScenarioKind.Boundary, $$"""
            import Net
            {{Helpers}}
            app <- Net.WebApiServer(1)
            app.Stop()
            app.Get("/users/{id}", (r) -> { return "id " + r.Param("id") })
            app.Get("/users/me", (r) -> { return "me" })
            app.Post("/users/me", (r) -> { return "[" + r.Body + "]" })
            app.Get("/none", (r) -> { return null })
            Exchange(app, Net.WebApiClient({{ClientUrl}}), (c) -> {
                log.Add(Send(() -> c.GetAsync("users/me")).Content)
                log.Add(Send(() -> c.GetAsync("users/7")).Content)
                log.Add(Send(() -> c.PostAsync("users/me")).Content)
                log.Add(Send(() -> c.GetAsync("none")).StatusCode.ToStr())
                log.Add(Send(() -> c.PostAsync("none")).StatusCode.ToStr())
            })
            app.Stop()
            app.Dispose()
            app.Dispose()
            Show()
            """, "me\nid 7\n[]\n204\n405\n"),
        Create("API-MOD-WEB020-N1", ["API-MOD-306", "API-MOD-307", "API-MOD-308", "API-MOD-309"], "invalid_args_negative", ScenarioKind.Error, $$"""
            import Net
            {{Helpers}}
            app <- Net.WebApiServer()
            app.Post("/a", (r) -> { return "a" })
            PrintLine(CodeOf(() -> { app.Post("/a", (r) -> { return "b" }) }))
            PrintLine(CodeOf(() -> { app.Post("/b", 1) }))
            PrintLine(CodeOf(() -> { app.Run("127.0.0.1") }) != "accepted")
            PrintLine(CodeOf(() -> { app.Stop(1) }) != "accepted")
            PrintLine(CodeOf(() -> { app.Dispose(1) }) != "accepted")
            """, "INVALID_OPERATION_ERROR\nARGUMENT_ERROR\ntrue\ntrue\ntrue\n")
    ];

    private static ConformanceCase Create(
        string caseId, string[] apiIds, string dimension, ScenarioKind kind, string source, string stdout) => new()
    {
        CaseId = caseId,
        ApiIds = apiIds,
        ScenarioIds = [.. apiIds.Select(id => $"{id}:{dimension}")],
        ScenarioKind = kind,
        SourceCode = source,
        EnvironmentDependencies = ["loopback_network"],
        Timeout = TimeSpan.FromSeconds(30),
        CommonExpectation = ModeExpectation.Success(stdout: stdout)
    };

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void WebApiRoundTrip_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        var port = WebApiHttpServer.FindAvailableLoopbackPort().ToString(CultureInfo.InvariantCulture);
        ConformanceHarness.Verify(caseDef with { SourceCode = caseDef.SourceCode.Replace(PortPlaceholder, port) });
    }

    /// <summary>
    /// 端口被真实占用时三模式都必须报告启动失败，且驱动端不得在监听就绪前发出连接；释放后同一端口可正常往返。
    /// </summary>
    [Fact]
    public void WebApiRoundTrip_OccupiedPort_FailsWithoutConnectingThenRecovers()
    {
        var template = Cases.Single(item => item.CaseId == "API-MOD-WEB015-N1");
        using var occupant = new TcpListener(IPAddress.Loopback, 0);
        occupant.Start();
        var port = ((IPEndPoint)occupant.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
        var caseDef = template with { SourceCode = template.SourceCode.Replace(PortPlaceholder, port) };

        var report = ConformanceRunner.Default.Run(caseDef);

        Assert.Equal(3, report.ModeResults.Count);
        Assert.All(report.ModeResults, result =>
        {
            Assert.Equal(ExecutionStatus.LanguageError, result.Execution.Status);
            Assert.Contains($"无法在 http://127.0.0.1:{port}/ 启动 HTTP 服务", string.Join('\n', result.FailureReasons));
        });
        Assert.False(
            occupant.Server.Poll(TimeSpan.FromMilliseconds(500), SelectMode.SelectRead),
            "监听尚未就绪时驱动端已发出连接，会触发 HttpListener 启动竞态。");

        occupant.Stop();
        // 本用例只补充验证恢复能力；同 CaseId 的正式覆盖证据由 MemberData 用例唯一登记，这里不得再写一份。
        ConformanceAssert.Pass(ConformanceHarness.RunCase(caseDef, verifyPostconditions: true));
    }

    [Fact]
    public void WebApiRoundTripSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
