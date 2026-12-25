
namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Net 客户端中正常路径尚不能由语言侧执行的入口及原因，对应场景仍是缺口。
/// 其余客户端入口经本机服务验证，见 <see cref="ApiNetClientContractTests"/>；
/// 需要传入语言集合或语言函数的入口（231、243..249）见 <see cref="ApiNetHostInteropConformanceTests"/>。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiNetModuleConformanceTests
{
    private static readonly Dictionary<string, string> UnexecutedEntries = new()
    {
        ["API-MOD-229"] = "HttpWebClient.ToString：类没有自己的实现，源码中的 ToString 属于 HttpResponse。",
    };

    [Fact]
    public void NetEntries_AreDeclaredUnexecuted()
    {
        Assert.All(UnexecutedEntries.Keys, id => Assert.True(CatalogRegistry.Default.HasApi(id), $"清单缺少 {id}"));
        // 一旦有正常例，就不应再列在这里。
        Assert.Empty(ApiNetClientContractTests.Cases.Concat(ApiNetHostInteropConformanceTests.Cases).SelectMany(c => c.ScenarioIds)
            .Intersect(UnexecutedEntries.Keys.Select(id => $"{id}:normal")));
    }
}
