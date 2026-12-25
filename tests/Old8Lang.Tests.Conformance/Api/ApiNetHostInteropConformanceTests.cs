using System.Globalization;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Net 客户端中需要传入语言集合或语言函数的入口（API-MOD-231、243..249）：经本机服务验证三种模式的真实往返。
/// </summary>
/// <remarks>宿主异步方法返回结果或任务都可接受：<c>Send</c>、<c>Wait</c> 兼容两种形式。</remarks>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiNetHostInteropConformanceTests(HostInteropLoopbackServer server) : IClassFixture<HostInteropLoopbackServer>
{
    /// <summary>执行前才替换为本机服务的端口。</summary>
    private const string PortPlaceholder = "18080";

    private const string NewSocket = $"WebSocketClient(\"ws://127.0.0.1:{PortPlaceholder}/\")";
    private const string UploadUrl = $"\"http://127.0.0.1:{PortPlaceholder}/up\"";
    private const string Files = "a <- \"{{TEMP_DIR}}/a.txt\"\nb <- \"{{TEMP_DIR}}/b.txt\"\nFile.FileWrite(a, \"one\")\nFile.FileWrite(b, \"two\")\n";

    private const string Helpers = """
        log <- {}
        func Send(call) {
            response <- call()
            try {
                response <- response.Result
            } catch e {
                return response
            }
            return response
        }
        func Wait(call) {
            task <- call()
            try {
                task.Wait()
            } catch e {
                return false
            }
            return true
        }
        func Show(count) {
            for n in [1~500] {
                if log.Count() >= count { break }
                Thread.Sleep(10)
            }
            for line in log { PrintLine(line) }
        }
        func Rejects(action) {
            try {
                action()
                return "accepted"
            } catch e {
                return e.ErrorCode
            }
        }

        """;

    private const string BadHandlers = """
        PrintLine(Rejects(() -> { c.METHOD("x") }))
        PrintLine(Rejects(() -> { c.METHOD(1) }))
        PrintLine(Rejects(() -> { c.METHOD(() -> { return 1 }) }))
        PrintLine(Rejects(() -> { c.METHOD((x, y) -> { return 1 }) }))
        """;

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        .. Four(231, "HttpWebClient()",
            $"PrintLine(Send(() -> c.UploadFilesAsync({UploadUrl}, [b, a])).Content)", "files:b.txt=two,files:a.txt=one",
            $$"""
            PrintLine(Send(() -> c.UploadFilesAsync({{UploadUrl}}, {a}, "doc", {"k": "v"})).Content)
            PrintLine(Send(() -> c.UploadFilesAsync({{UploadUrl}}, [a, a])).Content)
            """, "k=v,doc:a.txt=one\nfiles:a.txt=one,files:a.txt=one",
            $$"""
            PrintLine(Rejects(() -> { c.UploadFilesAsync({{UploadUrl}}, a) }))
            PrintLine(Rejects(() -> { c.UploadFilesAsync({{UploadUrl}}, [a, 1]) }))
            PrintLine(Rejects(() -> { c.UploadFilesAsync({{UploadUrl}}, [a, null]) }))
            pair <- (a, b)
            PrintLine(Rejects(() -> { c.UploadFilesAsync({{UploadUrl}}, pair) }))
            PrintLine(Rejects(() -> { c.UploadFilesAsync({{UploadUrl}}, [a], "doc", {"k": 1}) }))
            """, 5, Files),

        .. Four(243, NewSocket,
            """
            c.SetBinaryMessageReceivedHandler((data) -> { log.Add(data) })
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendBinaryAsync([3, 0, 255, 1]))
            Show(1)
            """, "[3, 0, 255, 1]",
            """
            c.SetBinaryMessageReceivedHandler((data) -> { log.Add(data.Length) })
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendBinaryAsync([]))
            Wait(() -> c.SendBinaryAsync({7, 8}))
            Show(2)
            """, "0\n2",
            """
            PrintLine(Rejects(() -> { c.SendBinaryAsync([256]) }))
            PrintLine(Rejects(() -> { c.SendBinaryAsync([1, -1]) }))
            PrintLine(Rejects(() -> { c.SendBinaryAsync([1.0]) }))
            PrintLine(Rejects(() -> { c.SendBinaryAsync(["1"]) }))
            PrintLine(Rejects(() -> { c.SendBinaryAsync([true]) }))
            PrintLine(Rejects(() -> { c.SendBinaryAsync("abc") }))
            """, 6),

        .. Handler(244, "SetBinaryMessageReceivedHandler",
            """
            total <- 0
            c.SetBinaryMessageReceivedHandler((data) -> {
                total <- total + data[0] + data[1]
                log.Add(total)
            })
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendBinaryAsync([1, 2]))
            Wait(() -> c.SendBinaryAsync([10, 20]))
            Show(2)
            """, "3\n33",
            """
            c.SetBinaryMessageReceivedHandler((data) -> { log.Add("replaced") })
            c.SetBinaryMessageReceivedHandler((data) -> { log.Add(data.Length + 5) })
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendBinaryAsync([1]))
            Show(1)
            """, "6"),

        .. Handler(245, "SetConnectedHandler",
            """
            c.SetConnectedHandler((m) -> { log.Add(m) })
            Wait(() -> c.ConnectAsync())
            Show(1)
            """, "Connected to WebSocket server",
            """
            c.SetConnectedHandler((m) -> { log.Add("removed") })
            c.SetConnectedHandler(null)
            c.SetTextMessageReceivedHandler((m) -> { log.Add(m) })
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendAsync("after"))
            Show(1)
            """, "after"),

        .. Handler(246, "SetDisconnectedHandler",
            """
            c.SetDisconnectedHandler((m) -> { log.Add(m) })
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.DisconnectAsync())
            Show(1)
            """, "Disconnected from WebSocket server",
            """
            c.SetDisconnectedHandler((m) -> { log.Add(m) })
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendAsync("close"))
            Show(1)
            PrintLine(c.IsConnected)
            """, "WebSocket connection closed\nfalse"),

        // 错误处理函数同时接收连接错误与消息处理函数自身的错误。
        .. Handler(247, "SetErrorHandler",
            """
            c.SetErrorHandler((e) -> { log.Add(e.Message.Length > 0) })
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendAsync("abort"))
            Show(1)
            """, "true",
            """
            c.SetErrorHandler((e) -> { log.Add(e.ErrorCode + " " + e.Message) })
            c.SetDisconnectedHandler((m) -> { log.Add(m) })
            c.SetTextMessageReceivedHandler((m) -> { throw ArgumentError("bad " + m) })
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendAsync("x"))
            Show(2)
            PrintLine(c.IsConnected)
            """, "ARGUMENT_ERROR bad x\nWebSocket error: message handler failed\nfalse"),

        Create(247, 5, "boundary", ScenarioKind.Boundary, "Net", $$"""
            c <- Net.{{NewSocket}}
            c.SetErrorHandler((e) -> { log.Add(e) })
            c.SetTextMessageReceivedHandler((m) -> { throw "raw " + m })
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendAsync("x"))
            Show(1)
            log.Clear()
            d <- Net.{{NewSocket}}
            async func Fail(m) {
                await Task.Delay(10)
                throw ArgumentError("async " + m)
            }
            d.SetErrorHandler((e) -> { log.Add(e.ErrorCode + " " + e.Message) })
            d.SetTextMessageReceivedHandler(Fail)
            Wait(() -> d.ConnectAsync())
            Wait(() -> d.SendAsync("y"))
            Show(1)
            """, "raw x\nARGUMENT_ERROR async y"),

        // 异步处理函数抛出的其他值同样原样交给错误处理函数（CMD-103 与宿主回调的组合）。
        Create(247, 6, "boundary", ScenarioKind.Boundary, "Net", $$"""
            c <- Net.{{NewSocket}}
            async func Fail(m) {
                await Task.Delay(10)
                throw "raw " + m
            }
            c.SetErrorHandler((e) -> {
                log.Add(typeof(e))
                log.Add(e)
            })
            c.SetTextMessageReceivedHandler(Fail)
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendAsync("x"))
            Show(2)
            """, "String\nraw x"),

        .. Handler(248, "SetMessageReceivedHandler",
            """
            c.SetMessageReceivedHandler((m) -> { log.Add(m) })
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendAsync("one"))
            Wait(() -> c.SendAsync("中"))
            Show(2)
            """, "one\n中",
            """
            c.SetTextMessageReceivedHandler((m) -> { log.Add("text") })
            c.SetMessageReceivedHandler((m) -> { log.Add("[" + m + "]") })
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendAsync(""))
            Show(1)
            """, "[]"),

        .. Handler(249, "SetTextMessageReceivedHandler",
            """
            func Receive(m) { log.Add("named " + m) }
            c.SetTextMessageReceivedHandler(Receive)
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendAsync("one"))
            Show(1)
            """, "named one",
            """
            async func Slow(m) {
                await Task.Delay(30)
                log.Add("slow " + m)
            }
            c.SetTextMessageReceivedHandler(Slow)
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendAsync("1"))
            Wait(() -> c.SendAsync("2"))
            Show(2)
            """, "slow 1\nslow 2"),

        // 处理函数在其他线程执行：主脚本同时计算不受影响，在处理函数内释放客户端也不会等待自身。
        Create(249, 5, "boundary", ScenarioKind.Boundary, "Net", $$"""
            c <- Net.{{NewSocket}}
            received <- 0
            c.SetTextMessageReceivedHandler((m) -> {
                part <- 0
                for i in [1~50] { part <- part + i }
                received <- received + part
                if m == "last" {
                    c.DisposeAsync()
                    log.Add(received)
                }
            })
            Wait(() -> c.ConnectAsync())
            total <- 0
            for n in [1~40] {
                Wait(() -> c.SendAsync("m"))
                for i in [1~50] { total <- total + i }
            }
            Wait(() -> c.SendAsync("last"))
            Show(1)
            PrintLine(total)
            PrintLine(c.IsConnected)
            """, "52275\n51000\nfalse")
    ];

    private static IEnumerable<ConformanceCase> Handler(int id, string method, string normal, string output,
        string boundary, string boundaryOutput) =>
        Four(id, NewSocket, normal, output, boundary, boundaryOutput, BadHandlers.Replace("METHOD", method), 4);

    /// <summary>四个维度各一个用例；导入维度以别名和选择性导入各构造一次客户端，重复正常例。</summary>
    private static IEnumerable<ConformanceCase> Four(int id, string construct, string normal, string output,
        string boundary, string boundaryOutput, string invalid, int rejected, string setup = "")
    {
        var name = construct[..construct.IndexOf('(')];
        var used = "func Use(c) {\n    log.Clear()\n    " + normal.Replace("\n", "\n    ") + "\n}\n";
        return
        [
            Create(id, 1, "normal", ScenarioKind.Normal, "Net", $"{setup}c <- Net.{construct}\n{normal}", output),
            Create(id, 2, "import_alias_and_selective", ScenarioKind.Normal, $"Net as N\nimport {{ {name} }} from Net",
                $"{setup}{used}Use(N.{construct})\nUse({construct})", $"{output}\n{output}"),
            Create(id, 3, "boundary", ScenarioKind.Boundary, "Net", $"{setup}c <- Net.{construct}\n{boundary}", boundaryOutput),
            Create(id, 4, "invalid_args_negative", ScenarioKind.Error, "Net", $"{setup}c <- Net.{construct}\n{invalid}",
                string.Join('\n', Enumerable.Repeat("ARGUMENT_ERROR", rejected)))
        ];
    }

    private static ConformanceCase Create(int id, int number, string dimension, ScenarioKind kind, string imports, string body,
        string expected) => new()
    {
        CaseId = $"API-MOD-HOST{id}-N{number}",
        ApiIds = [$"API-MOD-{id}"],
        ScenarioIds = [$"API-MOD-{id}:{dimension}"],
        ScenarioKind = kind,
        SourceCode = $"import {imports}\nimport File\n{Helpers}{body}",
        EnvironmentDependencies = ["loopback_network"],
        Timeout = TimeSpan.FromSeconds(30),
        IncludeVmRoundTrip = true,
        CommonExpectation = ModeExpectation.Success(stdout: expected + "\n")
    };

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void HostInterop_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef with
        {
            SourceCode = caseDef.SourceCode.Replace(PortPlaceholder, server.Port.ToString(CultureInfo.InvariantCulture))
        });
    }

    [Fact]
    public void HostInteropSuite_ValidatesAgainstCatalog() =>
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
}
