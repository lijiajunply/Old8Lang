
namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// WebApiServer 与请求对象入口（API-MOD-305..309、317..322、324..327）按分层单列为专项集成契约：
/// 注册、监听与回调需要真实 HTTP 往返，由三模式集成/传输测试与共享文件契约覆盖。
/// WebApiResponse（API-MOD-323、328..330）不需要网络，直接在这里验证构造与校验。
/// 317..322、324..327 的三模式行为用例见 <see cref="ApiWebApiRoundTripConformanceTests"/>。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiWebApiServerConformanceTests
{
    private static readonly Dictionary<string, string> SpecializedEntries = new()
    {
        ["API-MOD-305"] = "WebApiServer.Get：注册 GET 路由，回调经真实 HTTP 请求触发。",
        ["API-MOD-306"] = "WebApiServer.Post：注册 POST 路由，回调经真实 HTTP 请求触发。",
        ["API-MOD-307"] = "WebApiServer.Run：启动回环监听并阻塞处理请求。",
        ["API-MOD-308"] = "WebApiServer.Stop：停止服务并释放端口。",
        ["API-MOD-309"] = "WebApiServer.Dispose：释放服务资源。",
        ["API-MOD-317"] = "WebApiServer.Put：注册 PUT 路由，回调经真实 HTTP 请求触发。",
        ["API-MOD-318"] = "WebApiServer.Delete：注册 DELETE 路由，回调经真实 HTTP 请求触发。",
        ["API-MOD-319"] = "WebApiServer.Patch：注册 PATCH 路由，回调经真实 HTTP 请求触发。",
        ["API-MOD-320"] = "WebApiRequest.Param：读取路径参数。",
        ["API-MOD-321"] = "WebApiRequest.Query：读取查询参数。",
        ["API-MOD-322"] = "WebApiRequest.Header：读取请求头。",
        ["API-MOD-324"] = "WebApiServer.Before：注册前置处理函数。",
        ["API-MOD-325"] = "WebApiServer.After：注册后置处理函数。",
        ["API-MOD-326"] = "WebApiRequest.Set：保存本次请求的数据。",
        ["API-MOD-327"] = "WebApiRequest.Get：读取本次请求的数据。"
    };

    [Fact]
    public void WebApiServerEntries_AreDeclaredSpecialized()
    {
        Assert.All(SpecializedEntries.Keys, id => Assert.True(CatalogRegistry.Default.HasApi(id), $"清单缺少 {id}"));
        Assert.Equal(Enumerable.Range(305, 5).Concat(Enumerable.Range(317, 6)).Concat(Enumerable.Range(324, 4))
                .Select(n => $"API-MOD-{n:D3}"),
            SpecializedEntries.Keys.OrderBy(id => id, StringComparer.Ordinal));
    }

    private const string CodeOf = """
        func CodeOf(action) {
            try {
                action()
                return "accepted"
            } catch e {
                return e.ErrorCode
            }
        }
        """;

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-WEB001-N1",
            ApiIds = ["API-MOD-323"],
            ScenarioIds = ["API-MOD-323:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = $$"""
                import Net
                {{CodeOf}}
                PrintLine(CodeOf(() -> { Net.WebApiResponse(204) }))
                PrintLine(CodeOf(() -> { Net.WebApiResponse(201, {"id": 7}) }))
                PrintLine(CodeOf(() -> { Net.WebApiResponse(200, "x", {"Location": "/a", "Set-Cookie": ["a=1", "b=2"]}) }))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "accepted\naccepted\naccepted\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-WEB002-N1",
            ApiIds = ["API-MOD-323"],
            ScenarioIds = ["API-MOD-323:import_alias_and_selective"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = $$"""
                import Net as N
                import { WebApiResponse } from Net
                {{CodeOf}}
                PrintLine(CodeOf(() -> { N.WebApiResponse(200, "x") }))
                PrintLine(CodeOf(() -> { WebApiResponse(99) }))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "accepted\nARGUMENT_ERROR\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-WEB003-N1",
            ApiIds = ["API-MOD-323"],
            ScenarioIds = ["API-MOD-323:boundary"],
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = $$"""
                import Net
                {{CodeOf}}
                PrintLine(CodeOf(() -> { Net.WebApiResponse(199) }))
                PrintLine(CodeOf(() -> { Net.WebApiResponse(200) }))
                PrintLine(CodeOf(() -> { Net.WebApiResponse(599) }))
                PrintLine(CodeOf(() -> { Net.WebApiResponse(600) }))
                PrintLine(CodeOf(() -> { Net.WebApiResponse(304, null, {}) }))
                PrintLine(CodeOf(() -> { Net.WebApiResponse(200, null, null) }))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "ARGUMENT_ERROR\naccepted\naccepted\nARGUMENT_ERROR\naccepted\naccepted\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-WEB004-N1",
            ApiIds = ["API-MOD-323"],
            ScenarioIds = ["API-MOD-323:invalid_args_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = $$"""
                import Net
                {{CodeOf}}
                PrintLine(CodeOf(() -> { Net.WebApiResponse(204, "x") }))
                PrintLine(CodeOf(() -> { Net.WebApiResponse(200, "x", {"X-A": "a\r\nX-B: 1"}) }))
                PrintLine(CodeOf(() -> { Net.WebApiResponse(200, "x", {"X A": "1"}) }))
                PrintLine(CodeOf(() -> { Net.WebApiResponse(200, "x", {"Connection": "close"}) }))
                PrintLine(CodeOf(() -> { Net.WebApiResponse(200, "x", {"X-A": []}) }))
                PrintLine(CodeOf(() -> { Net.WebApiResponse(200, "x", {"X-A": "1", "x-a": "2"}) }))
                PrintLine(CodeOf(() -> { Net.WebApiResponse(200, () -> { return 1 }) }))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: string.Concat(Enumerable.Repeat("ARGUMENT_ERROR\n", 7)))
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-WEB005-N1",
            ApiIds = ["API-MOD-328", "API-MOD-329", "API-MOD-330"],
            ScenarioIds = ["API-MOD-328:normal", "API-MOD-329:normal", "API-MOD-330:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = $$"""
                import Net
                response <- Net.WebApiResponse(201, "x", {"X-A": "1"})
                PrintLine(response.Status)
                response.SetHeader("x-a", "2")
                response.SetHeader("X-B", ["b1", "b2"])
                response.SetHeader("Content-Type", "text/html")
                PrintLine(response.Header("X-A") + "," + response.Header("x-b") + "," + response.Header("content-type"))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "201\n2,b1,text/html\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-WEB006-N1",
            ApiIds = ["API-MOD-328", "API-MOD-329", "API-MOD-330"],
            ScenarioIds = ["API-MOD-328:import_alias_and_selective", "API-MOD-329:import_alias_and_selective", "API-MOD-330:import_alias_and_selective"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = $$"""
                import { WebApiResponse } from Net
                response <- WebApiResponse(200)
                response.SetHeader("X-A", "1")
                PrintLine(response.Status.ToStr() + response.Header("X-A"))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2001\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-WEB007-N1",
            ApiIds = ["API-MOD-328", "API-MOD-329", "API-MOD-330"],
            ScenarioIds = ["API-MOD-328:boundary", "API-MOD-329:boundary", "API-MOD-330:boundary"],
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = $$"""
                import Net
                response <- Net.WebApiResponse(599)
                PrintLine(response.Status)
                PrintLine(response.Header("X-None") == null)
                PrintLine(response.Header("Content-Type") == null)
                response.SetHeader("X-Empty", "")
                PrintLine("[" + response.Header("X-Empty") + "]")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "599\ntrue\ntrue\n[]\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-WEB008-N1",
            ApiIds = ["API-MOD-328", "API-MOD-329", "API-MOD-330"],
            ScenarioIds = ["API-MOD-328:invalid_args_negative", "API-MOD-329:invalid_args_negative", "API-MOD-330:invalid_args_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = $$"""
                import Net
                {{CodeOf}}
                response <- Net.WebApiResponse(200, "x", {"X-A": "1"})
                PrintLine(CodeOf(() -> { response.SetHeader("X-A", "a\r\nX-B: 1") }))
                PrintLine(CodeOf(() -> { response.SetHeader("X A", "1") }))
                PrintLine(CodeOf(() -> { response.SetHeader("Content-Length", "1") }))
                PrintLine(CodeOf(() -> { response.SetHeader("X-A", []) }))
                PrintLine(CodeOf(() -> { response.SetHeader("X-A", 1) }))
                PrintLine(CodeOf(() -> { response.Header() }))
                PrintLine(response.Header("X-A") + response.Status.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "ARGUMENT_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\n1200\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void WebApiResponseContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void WebApiSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
