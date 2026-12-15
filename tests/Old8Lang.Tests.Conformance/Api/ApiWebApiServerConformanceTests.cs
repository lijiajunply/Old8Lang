using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// WebApiServer 入口（API-MOD-305..309）按分层单列为专项集成契约：
/// 注册、监听与回调需要真实 HTTP 往返，由三模式集成/传输测试与共享文件契约覆盖。
/// </summary>
[Collection("Sequential")]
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
        ["API-MOD-309"] = "WebApiServer.Dispose：释放服务资源。"
    };

    [Fact]
    public void WebApiServerEntries_AreDeclaredSpecialized()
    {
        Assert.Equal(5, SpecializedEntries.Count);
        Assert.All(SpecializedEntries.Keys, id => Assert.True(CatalogRegistry.Default.HasApi(id), $"清单缺少 {id}"));
        Assert.Equal(Enumerable.Range(305, 5).Select(n => $"API-MOD-{n:D3}"),
            SpecializedEntries.Keys.OrderBy(id => id, StringComparer.Ordinal));
    }
}
