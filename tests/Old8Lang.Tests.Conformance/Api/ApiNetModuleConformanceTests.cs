using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Net 模块的五个客户端类（API-MOD-214..259）单列未执行清单。
/// 这些入口的能力集中在构造、Task/事件回调与网络 I/O 上，需要回环服务与 .NET 委托实参；
/// 按 Docs/API_REFERENCE.md §4.11 的结论，Old8Lang 侧直接可用性受限，不伪造三模式契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiNetModuleConformanceTests
{
    private static readonly Dictionary<string, string> UnexecutedEntries = new()
    {
        ["API-MOD-214"] = "SocketClient.ConnectAsync：需要回环 TCP 服务，且返回 Task 包装类型。",
        ["API-MOD-215"] = "SocketClient.Disconnect：依赖已建立的网络连接。",
        ["API-MOD-216"] = "SocketClient.Dispose：仅资源释放，无可断言的输出或副作用。",
        ["API-MOD-217"] = "SocketClient.ReceiveAsync：需要回环 TCP 服务与异步流解码。",
        ["API-MOD-218"] = "SocketClient.SendAsync：需要回环 TCP 服务。",
        ["API-MOD-219"] = "HttpWebClient.AddDefaultHeader：依赖后续 HTTP 请求才能观察效果。",
        ["API-MOD-220"] = "HttpWebClient.DeleteAsync：需要 HTTP 服务，返回 Task/响应对象。",
        ["API-MOD-221"] = "HttpWebClient.Dispose：仅资源释放，无可断言的输出或副作用。",
        ["API-MOD-222"] = "HttpWebClient.DownloadFileAsync：需要 HTTP 服务与文件系统组合。",
        ["API-MOD-223"] = "HttpWebClient.GetAsync：需要 HTTP 服务，返回 Task/响应对象。",
        ["API-MOD-224"] = "HttpWebClient.GetUnderlyingClient：返回 .NET HttpClient，无法按语言契约断言。",
        ["API-MOD-225"] = "HttpWebClient.PostAsync：需要 HTTP 服务与请求体。",
        ["API-MOD-226"] = "HttpWebClient.PutAsync：需要 HTTP 服务与请求体。",
        ["API-MOD-227"] = "HttpWebClient.RemoveDefaultHeader：依赖后续 HTTP 请求才能观察效果。",
        ["API-MOD-228"] = "HttpWebClient.SetTimeout：依赖后续请求超时行为才能观察。",
        ["API-MOD-229"] = "HttpWebClient.ToString：返回宿主包装描述，非语言级稳定契约。",
        ["API-MOD-230"] = "HttpWebClient.UploadFileAsync：需要 HTTP 服务与文件系统组合。",
        ["API-MOD-231"] = "HttpWebClient.UploadFilesAsync：需要 HTTP 服务与文件集合。",
        ["API-MOD-232"] = "MqttClientWrapper.ConnectAsync：需要外部 MQTT Broker。",
        ["API-MOD-233"] = "MqttClientWrapper.DisconnectAsync：依赖已建立的 MQTT 连接。",
        ["API-MOD-234"] = "MqttClientWrapper.Dispose：仅资源释放，无可断言的输出或副作用。",
        ["API-MOD-235"] = "MqttClientWrapper.DisposeAsync：仅资源释放，无可断言的输出或副作用。",
        ["API-MOD-236"] = "MqttClientWrapper.PublishAsync：需要外部 MQTT Broker。",
        ["API-MOD-237"] = "MqttClientWrapper.SubscribeAsync：需要外部 MQTT Broker 与回调。",
        ["API-MOD-238"] = "MqttClientWrapper.UnsubscribeAsync：需要已订阅的 MQTT 主题。",
        ["API-MOD-239"] = "WebSocketClient.ConnectAsync：需要回环 WebSocket 服务。",
        ["API-MOD-240"] = "WebSocketClient.DisconnectAsync：依赖已建立的 WebSocket 连接。",
        ["API-MOD-241"] = "WebSocketClient.DisposeAsync：仅资源释放，无可断言的输出或副作用。",
        ["API-MOD-242"] = "WebSocketClient.SendAsync：需要回环 WebSocket 服务。",
        ["API-MOD-243"] = "WebSocketClient.SendBinaryAsync：需要回环 WebSocket 服务。",
        ["API-MOD-244"] = "WebSocketClient.SetBinaryMessageReceivedHandler：事件回调为 .NET 委托。",
        ["API-MOD-245"] = "WebSocketClient.SetConnectedHandler：事件回调为 .NET 委托。",
        ["API-MOD-246"] = "WebSocketClient.SetDisconnectedHandler：事件回调为 .NET 委托。",
        ["API-MOD-247"] = "WebSocketClient.SetErrorHandler：事件回调为 .NET 委托。",
        ["API-MOD-248"] = "WebSocketClient.SetMessageReceivedHandler：事件回调为 .NET 委托。",
        ["API-MOD-249"] = "WebSocketClient.SetTextMessageReceivedHandler：事件回调为 .NET 委托。",
        ["API-MOD-250"] = "WebApiClient.AddDefaultHeader：依赖后续 HTTP 请求才能观察效果。",
        ["API-MOD-251"] = "WebApiClient.DeleteAsync：需要 HTTP 服务，返回 Task/响应对象。",
        ["API-MOD-252"] = "WebApiClient.Dispose：仅资源释放，无可断言的输出或副作用。",
        ["API-MOD-253"] = "WebApiClient.GetAsync：需要 HTTP 服务，返回 Task/响应对象。",
        ["API-MOD-254"] = "WebApiClient.GetUnderlyingClient：返回 .NET HttpClient，无法按语言契约断言。",
        ["API-MOD-255"] = "WebApiClient.PatchAsync：需要 HTTP 服务与请求体。",
        ["API-MOD-256"] = "WebApiClient.PostAsync：需要 HTTP 服务与请求体。",
        ["API-MOD-257"] = "WebApiClient.PutAsync：需要 HTTP 服务与请求体。",
        ["API-MOD-258"] = "WebApiClient.RemoveDefaultHeader：依赖后续 HTTP 请求才能观察效果。",
        ["API-MOD-259"] = "WebApiClient.SetTimeout：依赖后续请求超时行为才能观察。"
    };

    [Fact]
    public void NetEntries_AreDeclaredUnexecuted()
    {
        Assert.Equal(46, UnexecutedEntries.Count);
        Assert.All(UnexecutedEntries.Keys, id => Assert.True(CatalogRegistry.Default.HasApi(id), $"清单缺少 {id}"));
        Assert.Equal(Enumerable.Range(214, 46).Select(n => $"API-MOD-{n:D3}"),
            UnexecutedEntries.Keys.OrderBy(id => id, StringComparer.Ordinal));
    }
}
