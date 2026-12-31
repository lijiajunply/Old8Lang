using System.Globalization;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Net 客户端（API-MOD-214..259）经本机服务的真实往返。
/// 宿主异步方法返回任务（CMD-105），同步函数 <c>Send</c>、<c>Wait</c> 分别用 <c>Result</c>、<c>Wait()</c> 等待。
/// </summary>
[Trait("Category", "Conformance")]
public class ApiNetClientContractTests(LoopbackEchoServer server) : IClassFixture<LoopbackEchoServer>
{
    private const string HttpPort = "18080";
    private const string TcpPort = "18081";
    private const string MqttPort = "18082";
    private const string Url = "http://127.0.0.1:" + HttpPort + "/";

    private const string Helpers = """
        func Send(call) {
            return call().Result
        }
        func Wait(call) {
            call().Wait()
        }
        func Closed(client) {
            for n in [1~300] {
                if not client.IsConnected { return true }
                Thread.Sleep(10)
            }
            return false
        }
        func Last(expected) { return Poll("last", expected) }
        func Broker(expected) { return Poll("mqtt", expected) }
        func Poll(path, expected) {
            reader <- Net.HttpWebClient()
            content <- ""
            for n in [1~300] {
                content <- Send(() -> reader.GetAsync("http://127.0.0.1:18080/" + path)).Content
                if content == expected { return content }
                Thread.Sleep(10)
            }
            return content
        }
        func Rejects(action) {
            try {
                action()
                return "accepted"
            } catch e {
                return e.ErrorCode is string and e.ErrorCode != "NAME_ERROR"
            }
        }

        """;

    /// <summary>两个 HTTP 客户端：名称、构造表达式、地址前缀，以及依次对应的清单编号。</summary>
    private sealed record Client(string Name, string New, string Root, int Header, int Delete, int Dispose, int Get, int Underlying,
        int Post, int Put, int Remove, int Timeout);

    private static readonly Client[] Clients =
    [
        new("HttpWebClient", "HttpWebClient()", Url, 219, 220, 221, 223, 224, 225, 226, 227, 228),
        new("WebApiClient", $"WebApiClient(\"{Url}\")", "", 250, 251, 252, 253, 254, 256, 257, 258, 259)
    ];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        .. Clients.SelectMany(HttpCases),
        .. Four(255, Clients[1], "PrintLine(Send(() -> c.PatchAsync(\"a\", {\"k\": 1})).Content)", "PATCH /a [none] {\"k\":1}",
            "PrintLine(Send(() -> c.PatchAsync(\"a\")).Content)\nPrintLine(Send(() -> c.PatchAsync(\"missing\")).StatusCode)", "PATCH /a [none] \n404",
            "Send(() -> c.PatchAsync())"),
        .. Four(222, Clients[0],
            $"p <- \"{{{{TEMP_DIR}}}}/a.txt\"\nPrintLine(Send(() -> c.DownloadFileAsync(\"{Url}file\", p)).StatusCode)\nPrintLine(File.FileRead(p))", "200\nGET /file [none] ",
            $"p <- \"{{{{TEMP_DIR}}}}/n/a.txt\"\nSend(() -> c.DownloadFileAsync(\"{Url}empty\", p))\nPrintLine(\"[\" + File.FileRead(p) + \"]\")\nq <- \"{{{{TEMP_DIR}}}}/b.txt\"\nPrintLine(Send(() -> c.DownloadFileAsync(\"{Url}missing\", q)).StatusCode)\nPrintLine(File.FileExists(q))", "[]\n404\nfalse",
            $"Send(() -> c.DownloadFileAsync(\"{Url}file\"))"),
        .. Four(230, Clients[0],
            $"p <- \"{{{{TEMP_DIR}}}}/a.txt\"\nFile.FileWrite(p, \"hi\")\nPrintLine(Send(() -> c.UploadFileAsync(\"{Url}up\", p)).Content)", "POST /up [none] file:a.txt=hi",
            $"p <- \"{{{{TEMP_DIR}}}}/a.txt\"\nFile.FileWrite(p, \"\")\nPrintLine(Send(() -> c.UploadFileAsync(\"{Url}up\", p, \"doc\", \"b.txt\")).Content)", "POST /up [none] doc:b.txt=",
            $"Send(() -> c.UploadFileAsync(\"{Url}up\"))"),
        // 其余场景见 ApiNetHostInteropConformanceTests，此处验证缺少参数。
        Invalid(231, "Net.HttpWebClient()", $"c.UploadFilesAsync(\"{Url}up\")", ""),

        .. Socket(214, "Wait(() -> c.ConnectAsync())\nPrintLine(c.IsConnected)", "true",
            "PrintLine(c.IsConnected)\nWait(() -> c.ConnectAsync())\nPrintLine(c.IsReadClosed)", "false\nfalse", "c.ConnectAsync(1, 2)"),
        .. Socket(218, "Wait(() -> c.ConnectAsync())\nWait(() -> c.SendAsync(\"hello\"))\nPrintLine(Send(() -> c.ReceiveAsync()))", "hello",
            "Wait(() -> c.ConnectAsync())\nWait(() -> c.SendAsync(\"\"))\nWait(() -> c.SendAsync(\"中\"))\nPrintLine(Send(() -> c.ReceiveAsync()))", "中", "c.SendAsync()"),
        .. Socket(217, "Wait(() -> c.ConnectAsync())\nWait(() -> c.SendAsync(\"abc\"))\nPrintLine(Send(() -> c.ReceiveAsync(1024)))", "abc",
            "Wait(() -> c.ConnectAsync())\nWait(() -> c.SendAsync(\"abc\"))\nPrintLine(Send(() -> c.ReceiveAsync(1)))\nPrintLine(Send(() -> c.ReceiveAsync(2)))", "a\nbc", "c.ReceiveAsync(1, 2)"),
        Invalid(217, $"Net.SocketClient(\"127.0.0.1\", {TcpPort})", "c.ReceiveAsync(\"x\")"),
        .. Socket(215, "Wait(() -> c.ConnectAsync())\nc.Disconnect()\nPrintLine(c.IsConnected)", "false",
            "c.Disconnect()\nWait(() -> c.ConnectAsync())\nPrintLine(c.IsConnected)\nc.Disconnect()\nc.Disconnect()\nPrintLine(c.IsConnected)", "true\nfalse", "c.Disconnect(1)"),
        .. Socket(216, "Wait(() -> c.ConnectAsync())\nc.Dispose()\nPrintLine(c.IsConnected)", "false",
            "c.Dispose()\nc.Dispose()\nPrintLine(c.IsConnected)", "false", "c.Dispose(1)"),

        .. WebSocket(239, "Wait(() -> c.ConnectAsync())\nPrintLine(c.IsConnected)", "true",
            "PrintLine(c.IsConnected)\nWait(() -> c.ConnectAsync(null))\nPrintLine(c.IsConnected)", "false\ntrue", "c.ConnectAsync(1, 2)"),
        .. WebSocket(240, "Wait(() -> c.ConnectAsync())\nWait(() -> c.DisconnectAsync())\nPrintLine(c.IsConnected)", "false",
            "Wait(() -> c.DisconnectAsync())\nWait(() -> c.ConnectAsync())\nWait(() -> c.DisconnectAsync())\nWait(() -> c.DisconnectAsync())\nPrintLine(c.IsConnected)", "false", "c.DisconnectAsync(1)"),
        // DisposeAsync 在 VM 中返回 ValueTask，不能用 Wait 等待，因此轮询状态。
        .. WebSocket(241, "Wait(() -> c.ConnectAsync())\nc.DisposeAsync()\nPrintLine(Closed(c))", "true",
            "Wait(() -> c.ConnectAsync())\nc.DisposeAsync()\nPrintLine(Closed(c))\nc.DisposeAsync()\nPrintLine(Closed(c))", "true\ntrue", "c.DisposeAsync(1)"),
        .. WebSocket(242, "Wait(() -> c.ConnectAsync())\nWait(() -> c.SendAsync(\"hi\"))\nPrintLine(Last(\"Text:6869\"))", "Text:6869",
            "Wait(() -> c.ConnectAsync())\nWait(() -> c.SendAsync(\"x\"))\nWait(() -> c.SendAsync(\"\"))\nPrintLine(Last(\"Text:\"))\nWait(() -> c.SendAsync(\"中\"))\nPrintLine(Last(\"Text:E4B8AD\"))", "Text:\nText:E4B8AD", "c.SendAsync()"),
        // 其余场景见 ApiNetHostInteropConformanceTests，此处验证缺少参数。
        Invalid(243, $"Net.WebSocketClient(\"ws://127.0.0.1:{HttpPort}/\")", "c.SendBinaryAsync()", ""),
        // 其余场景见 ApiNetHostInteropConformanceTests，此处验证缺少参数。
        .. new[]
            {
                (244, "SetBinaryMessageReceivedHandler"), (245, "SetConnectedHandler"), (246, "SetDisconnectedHandler"),
                (247, "SetErrorHandler"), (248, "SetMessageReceivedHandler"), (249, "SetTextMessageReceivedHandler")
            }
            .Select(h => Invalid(h.Item1, $"Net.WebSocketClient(\"ws://127.0.0.1:{HttpPort}/\")", $"c.{h.Item2}()", "")),

        .. Mqtt(232, "Wait(() -> c.ConnectAsync(\"id1\"))\nPrintLine(Broker(\"connected anonymous\"))", "connected anonymous",
            "Wait(() -> c.ConnectAsync(\"id1\", \"user\", \"secret\", 5))\nPrintLine(Broker(\"connected user\"))\nWait(() -> c.ConnectAsync())\nPrintLine(Broker(\"connected user\"))", "connected user\nconnected user",
            "c.ConnectAsync(1, 2, 3, 4, 5, 6, 7)"),
        .. Mqtt(233, "Wait(() -> c.ConnectAsync(\"id1\"))\nWait(() -> c.DisconnectAsync())\nPrintLine(Broker(\"connected anonymous;disconnected\"))", "connected anonymous;disconnected",
            "Wait(() -> c.DisconnectAsync())\nWait(() -> c.ConnectAsync(\"id1\"))\nWait(() -> c.DisconnectAsync())\nWait(() -> c.DisconnectAsync())\nPrintLine(Broker(\"connected anonymous;disconnected\"))", "connected anonymous;disconnected",
            "c.DisconnectAsync(1, 2, 3)"),
        .. Mqtt(234, "Wait(() -> c.ConnectAsync(\"id1\"))\nc.Dispose()\nPrintLine(Broker(\"connected anonymous;disconnected\"))", "connected anonymous;disconnected",
            "Wait(() -> c.ConnectAsync(\"id1\"))\nc.Dispose()\nc.Dispose()\nPrintLine(Broker(\"connected anonymous;disconnected\"))", "connected anonymous;disconnected", "c.Dispose(1, 2)"),
        .. Mqtt(235, "Wait(() -> c.ConnectAsync(\"id1\"))\nc.DisposeAsync()\nPrintLine(Broker(\"connected anonymous;disconnected\"))", "connected anonymous;disconnected",
            "c.DisposeAsync()\nd <- Net.MqttClientWrapper(\"127.0.0.1\", 18082)\nWait(() -> d.ConnectAsync(\"id1\"))\nd.DisposeAsync()\nPrintLine(Broker(\"connected anonymous;disconnected\"))", "connected anonymous;disconnected",
            "c.DisposeAsync(1, 2)"),
        .. Mqtt(236, "Wait(() -> c.ConnectAsync(\"id1\"))\nWait(() -> c.PublishAsync(\"a/b\", \"hi\"))\nPrintLine(Broker(\"connected anonymous;pub a/b [hi] 0 once\"))", "connected anonymous;pub a/b [hi] 0 once",
            "Wait(() -> c.ConnectAsync(\"id1\"))\nWait(() -> c.PublishAsync(\"a\", \"\", 2, true))\nPrintLine(Broker(\"connected anonymous;pub a [] 2 retain\"))", "connected anonymous;pub a [] 2 retain", "c.PublishAsync(\"a\")"),
        .. Mqtt(237, "Wait(() -> c.ConnectAsync(\"id1\"))\nWait(() -> c.SubscribeAsync(\"a/b\"))\nPrintLine(Broker(\"connected anonymous;sub a/b 0\"))", "connected anonymous;sub a/b 0",
            "Wait(() -> c.ConnectAsync(\"id1\"))\nWait(() -> c.SubscribeAsync(\"a/#\", 2))\nPrintLine(Broker(\"connected anonymous;sub a/# 2\"))", "connected anonymous;sub a/# 2", "c.SubscribeAsync()"),
        .. Mqtt(238, "Wait(() -> c.ConnectAsync(\"id1\"))\nWait(() -> c.SubscribeAsync(\"a\"))\nWait(() -> c.UnsubscribeAsync(\"a\"))\nPrintLine(Broker(\"connected anonymous;sub a 0;unsub a\"))", "connected anonymous;sub a 0;unsub a",
            "Wait(() -> c.ConnectAsync(\"id1\"))\nWait(() -> c.UnsubscribeAsync(\"none\"))\nWait(() -> c.PublishAsync(\"a\", \"x\"))\nPrintLine(Broker(\"connected anonymous;unsub none;pub a [x] 0 once\"))", "connected anonymous;unsub none;pub a [x] 0 once", "c.UnsubscribeAsync()")
    ];

    private static IEnumerable<ConformanceCase> Mqtt(int id, string normal, string output, string boundary, string boundaryOutput, string invalid) =>
        Four(id, new("MqttClientWrapper", $"MqttClientWrapper(\"127.0.0.1\", {MqttPort})", "", 0, 0, 0, 0, 0, 0, 0, 0, 0), normal, output, boundary, boundaryOutput, invalid);

    private static ConformanceCase Invalid(int id, string construct, string call, string suffix = "-value") =>
        Contract.Ok($"API-MOD-{id}-invalid_args_negative{suffix}", $"API-MOD-{id}:invalid_args_negative",
            $"import Net\n{Helpers}c <- {construct}\nPrintLine(Rejects(() -> {{ {call} }}))", "true") with
        {
            EnvironmentDependencies = ["loopback_network"]
        };

    private static IEnumerable<ConformanceCase> WebSocket(int id, string normal, string output, string boundary, string boundaryOutput, string invalid) =>
        Four(id, new("WebSocketClient", $"WebSocketClient(\"ws://127.0.0.1:{HttpPort}/\")", "", 0, 0, 0, 0, 0, 0, 0, 0, 0), normal, output, boundary, boundaryOutput, invalid);

    private static IEnumerable<ConformanceCase> HttpCases(Client c)
    {
        var body = c.Root.Length > 0 ? "\"x\"" : "{\"k\": 1}";
        var sent = c.Root.Length > 0 ? "x" : "{\"k\":1}";
        var get = $"PrintLine(Send(() -> c.GetAsync(\"{c.Root}a\")).Content)";
        return
        [
            .. Four(c.Get, c, $"r <- Send(() -> c.GetAsync(\"{c.Root}a?q=1\"))\nPrintLine(r.Content)\nPrintLine(r.StatusCode)\nPrintLine(r.IsSuccessStatusCode)",
                "GET /a?q=1 [none] \n200\ntrue",
                $"r <- Send(() -> c.GetAsync(\"{c.Root}missing\"))\nPrintLine(r.StatusCode)\nPrintLine(r.IsSuccessStatusCode)\nPrintLine(\"[\" + Send(() -> c.GetAsync(\"{c.Root}empty\")).Content + \"]\")",
                "404\nfalse\n[]", "Send(() -> c.GetAsync())"),
            .. Four(c.Delete, c, $"PrintLine(Send(() -> c.DeleteAsync(\"{c.Root}a/1\")).Content)", "DELETE /a/1 [none] ",
                $"PrintLine(Send(() -> c.DeleteAsync(\"{c.Root}missing\")).StatusCode)", "404", "Send(() -> c.DeleteAsync())"),
            .. Four(c.Post, c, $"PrintLine(Send(() -> c.PostAsync(\"{c.Root}type\", {body})).Content)", $"POST /type [none] {sent} <application/json; charset=utf-8>",
                $"PrintLine(Send(() -> c.PostAsync(\"{c.Root}a\", {(c.Root.Length > 0 ? "\"\"" : "null")})).Content)", "POST /a [none] ", "Send(() -> c.PostAsync())"),
            .. Four(c.Put, c, $"PrintLine(Send(() -> c.PutAsync(\"{c.Root}type\", {body})).Content)", $"PUT /type [none] {sent} <application/json; charset=utf-8>",
                $"PrintLine(Send(() -> c.PutAsync(\"{c.Root}a\", {(c.Root.Length > 0 ? "\"\"" : "null")})).Content)", "PUT /a [none] ", "Send(() -> c.PutAsync())"),
            .. Four(c.Header, c, $"c.AddDefaultHeader(\"X-Token\", \"abc\")\n{get}", "GET /a [abc] ",
                $"c.AddDefaultHeader(\"X-Token\", \"a\")\nc.AddDefaultHeader(\"X-Token\", \"b\")\n{get}", "GET /a [b] ", "c.AddDefaultHeader(\"X-Token\")"),
            .. Four(c.Remove, c, $"c.AddDefaultHeader(\"X-Token\", \"abc\")\nc.RemoveDefaultHeader(\"X-Token\")\n{get}", "GET /a [none] ",
                $"c.AddDefaultHeader(\"X-Token\", \"abc\")\nc.RemoveDefaultHeader(\"X-Other\")\n{get}", "GET /a [abc] ", "c.RemoveDefaultHeader()"),
            .. Four(c.Timeout, c, $"c.SetTimeout(20000)\n{get}", "GET /a [none] ",
                $"c.SetTimeout(300)\nr <- \"timed out\"\ntry {{\n    r <- Send(() -> c.GetAsync(\"{c.Root}slow\")).StatusCode\n}} catch e {{\n    r <- \"timed out\"\n}}\nPrintLine(r)", "timed out",
                "c.SetTimeout()"),
            Invalid(c.Timeout, $"Net.{c.New}", "c.SetTimeout(0)"),
            .. Four(c.Underlying, c, "c.SetTimeout(5000)\nPrintLine(c.GetUnderlyingClient().Timeout.ToString())", "00:00:05",
                "PrintLine(c.GetUnderlyingClient().Timeout.ToString())", "00:01:40", "c.GetUnderlyingClient(1)"),
            .. Four(c.Dispose, c, $"{get}\nc.Dispose()\nr <- \"closed\"\ntry {{\n    r <- Send(() -> c.GetAsync(\"{c.Root}a\")).StatusCode\n}} catch e {{\n    r <- \"closed\"\n}}\nPrintLine(r)", "GET /a [none] \nclosed",
                "c.Dispose()\nc.Dispose()\nPrintLine(\"ok\")", "ok", "c.Dispose(1)")
        ];
    }

    private static IEnumerable<ConformanceCase> Socket(int id, string normal, string output, string boundary, string boundaryOutput, string invalid) =>
        Four(id, new("SocketClient", $"SocketClient(\"127.0.0.1\", {TcpPort})", "", 0, 0, 0, 0, 0, 0, 0, 0, 0), normal, output, boundary, boundaryOutput, invalid);

    /// <summary>四个维度各一个用例；导入维度分别以别名和选择性导入构造客户端，再重复正常例。</summary>
    private static IEnumerable<ConformanceCase> Four(int id, Client client, string normal, string output, string boundary,
        string boundaryOutput, string invalid)
    {
        // T-06：网络/WebSocket 用例失败时把客户端连接状态和错误消息写入 stdout，便于留存现场。
        // 成功路径不输出，预期 stdout 不变。
        var scoped = "func Use(c) {\n    try {\n        " + normal.Replace("\n", "\n        ") +
                     "\n    } catch e {\n        PrintLine(\"client-state:\" + c.IsConnected.ToStr() + \":\" + e.ErrorCode + \":\" + e.Message)\n        throw e\n    }\n}\n";
        return
        [
            Create("normal", "Net", $"c <- Net.{client.New}\n{normal}", output),
            Create("import_alias_and_selective", $"Net as N\nimport {{ {client.Name} }} from Net", $"{scoped}Use(N.{client.New})\nUse({client.New})", $"{output}\n{output}"),
            Create("boundary", "Net", $"c <- Net.{client.New}\n{boundary}", boundaryOutput),
            Create("invalid_args_negative", "Net", $"c <- Net.{client.New}\nPrintLine(Rejects(() -> {{ {invalid} }}))", "true")
        ];

        ConformanceCase Create(string dimension, string imports, string body, string expected) =>
            Contract.Ok($"API-MOD-{id}-{dimension}", $"API-MOD-{id}:{dimension}", $"import {imports}\nimport Net\nimport File\n{Helpers}{body}", expected) with
            {
                EnvironmentDependencies = ["loopback_network"], Timeout = TimeSpan.FromSeconds(30)
            };
    }

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void NetClient_RoundTrips(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef with
        {
            SourceCode = caseDef.SourceCode
                .Replace(HttpPort, server.HttpPort.ToString(CultureInfo.InvariantCulture))
                .Replace(TcpPort, server.TcpPort.ToString(CultureInfo.InvariantCulture))
                .Replace(MqttPort, server.MqttPort.ToString(CultureInfo.InvariantCulture))
        });
    }
}
