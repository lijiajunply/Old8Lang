using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Old8Lang.Tests.Conformance.Language.Adjudicated;

/// <summary>
/// 2026-12-25 裁定：异步函数和 <c>list.Map</c> 回调抛出的值原样传播，宿主异步方法返回任务并由 <c>await</c> 取得结果。
/// </summary>
/// <remarks>依据见 changes/2026-12-23-语言契约测试体系/design.md §6 的 CMD-103 至 CMD-105。</remarks>
[Trait("Category", "Conformance")]
public class AdjudicatedAsyncAndCallbackTests
{
    /// <summary>执行前替换为回环服务的地址。</summary>
    private const string UrlPlaceholder = "http://loopback.test/";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("CMD-103-RAW", "SYN-ERR-004:try_catch_finally_using_await", """
            async func now() { throw "x" }
            async func later() {
                await Task.Delay(1)
                throw "x"
            }
            async func rethrow() {
                try {
                    await later()
                } catch e {
                    throw e
                }
            }
            for f in {now, later, rethrow} {
                try {
                    await f()
                } catch e {
                    PrintLine(typeof(e))
                    PrintLine(e.ToStr())
                }
            }
            """, """
            String
            x
            String
            x
            String
            x
            """),

        Contract.Ok("CMD-103-VALUES", "SYN-ERR-004:try_catch_finally_using_await", """
            async func list() { throw {1, 2} }
            async func number() { throw 42 }
            async func nothing() { throw null }
            try { await list() } catch e { PrintLine(e[1]) }
            try { await number() } catch e { PrintLine(e + 1) }
            try { await nothing() } catch e { PrintLine(e == null) }
            """, """
            2
            43
            true
            """),

        // 结构化错误不受影响：类型、错误码、行号和消息都来自原错误。行号另列。
        Contract.Ok("CMD-103-STRUCTURED", "SYN-ERR-004:try_catch_finally_using_await", """
            async func made() {
                await Task.Delay(1)
                throw ValueError("bad value")
            }
            async func zero() {
                await Task.Delay(1)
                return 1 / 0
            }
            for f in {made, zero} {
                try {
                    await f()
                } catch e {
                    PrintLine(typeof(e))
                    PrintLine(e.ErrorCode + "|" + e.Message)
                }
            }
            """, """
            ValueError
            VALUE_ERROR|bad value
            ZeroDivisionError
            ZERO_DIVISION_ERROR|除零错误
            """),

        Contract.Ok("CMD-104-RAW", "SYN-ERR-001:propagation_contexts", """
            func bad(x) { throw "x" }
            xs <- {1, 2}
            try {
                ys <- xs.Map(bad)
            } catch e {
                PrintLine(typeof(e))
                PrintLine(e.ToStr())
            }
            try {
                ys <- xs.Map((x) -> { throw {"k": x} })
            } catch e {
                PrintLine(e["k"])
            }
            try {
                ys <- xs.Map((x) -> { throw null })
            } catch e {
                PrintLine(e == null)
            }
            PrintLine(xs.Map((x) -> x * 2))
            """, """
            String
            x
            1
            true
            [2, 4]
            """),

        // 回调之外的错误仍由方法报告，不当作回调抛出的值。
        Contract.Ok("CMD-104-STRUCTURED", "SYN-ERR-001:propagation_contexts", """
            func made(x) { throw ValueError("bad value") }
            xs <- {1, 2}
            try {
                ys <- xs.Map(made)
            } catch e {
                PrintLine(typeof(e))
                PrintLine(e.ErrorCode + "|" + e.Message)
            }
            try {
                ys <- xs.Map("not a function")
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            ValueError
            VALUE_ERROR|bad value
            INVALID_OPERATION_ERROR
            """),

        Contract.Error("CMD-103-LINE", "SYN-ERR-004:try_catch_finally_using_await", """
            async func made() {
                await Task.Delay(1)
                throw ValueError("bad value")
            }
            await made()
            """, "VALUE_ERROR", 3),

        Contract.Ok("CMD-104-LINE", "SYN-ERR-001:propagation_contexts", """
            func made(x) {
                throw ValueError("bad value")
            }
            try {
                ys <- {1, 2}.Map(made)
            } catch e {
                PrintLine(e.Line)
            }
            """, "2")
    ];

    // 服务端扣住 /held，直到收到 /release：若调用会隐式等待，第一行就无法返回。
    public static IReadOnlyList<ConformanceCase> HostCases { get; } =
    [
        Contract.Ok("CMD-105-RESULT", "SYN-ERR-004:normal", $$"""
            import Net
            client <- Net.WebApiClient("{{UrlPlaceholder}}")
            client.SetTimeout(5000)
            held <- client.GetAsync("held")
            released <- await client.GetAsync("release")
            PrintLine(released.Content)
            response <- await held
            PrintLine(response.StatusCode)
            PrintLine(response.Content)
            PrintLine(held.Result.Content)
            """, """
            release
            200
            held
            held
            """),

        Contract.Ok("CMD-105-VOID", "SYN-ERR-004:await_void_vs_null", $$"""
            import Net
            socket <- Net.SocketClient("127.0.0.1", 18080)
            pending <- socket.ConnectAsync()
            nothing <- await pending
            PrintLine(nothing == null)
            PrintLine(socket.IsConnected)
            socket.Disconnect()
            """, """
            false
            true
            """),

        // 连接失败只在 await 时抛出，保留宿主异常的类型名和消息；构造参数错误仍同步抛出。
        Contract.Ok("CMD-105-FAULT", "SYN-ERR-004:try_catch_finally_using_await", """
            import Net
            client <- Net.WebApiClient("http://127.0.0.1:1/")
            pending <- client.GetAsync("x")
            PrintLine("called")
            try {
                response <- await pending
                PrintLine("accepted")
            } catch e {
                PrintLine(typeof(e))
                PrintLine(e.ErrorCode)
                PrintLine(e.Message.Contains("127.0.0.1:1"))
            }
            """, """
            called
            HttpRequestException
            RUNTIME_ERROR
            true
            """),

        // 宿主任务自身超时或取消是普通失败：catch、finally 和后续语句都要执行，不能当成脚本被取消。
        Contract.Ok("CMD-105-TIMEOUT", "SYN-ERR-004:try_catch_finally_using_await", $$"""
            import Net
            client <- Net.WebApiClient("{{UrlPlaceholder}}")
            client.SetTimeout(400)
            async func fetch() { return await client.GetAsync("held") }
            try {
                response <- await client.GetAsync("held")
                PrintLine("accepted")
            } catch e {
                PrintLine(typeof(e))
                PrintLine(e.ErrorCode)
                PrintLine(e.Message.Contains("Timeout"))
            } finally {
                PrintLine("finally")
            }
            PrintLine("after")
            try {
                response <- await fetch()
                PrintLine("accepted")
            } catch e {
                PrintLine(typeof(e))
                PrintLine(e.ErrorCode)
                PrintLine(e.Message.Contains("Timeout"))
            } finally {
                PrintLine("finally")
            }
            PrintLine("after")
            """, """
            TaskCanceledException
            RUNTIME_ERROR
            true
            finally
            after
            TaskCanceledException
            RUNTIME_ERROR
            true
            finally
            after
            """),

        // 请求进行中释放客户端，宿主任务直接变为已取消。
        Contract.Ok("CMD-105-CANCEL", "SYN-ERR-004:try_catch_finally_using_await", $$"""
            import Net
            client <- Net.WebApiClient("{{UrlPlaceholder}}")
            pending <- client.GetAsync("held")
            Thread.Sleep(50)
            client.Dispose()
            try {
                response <- await pending
                PrintLine("accepted")
            } catch e {
                PrintLine(typeof(e))
                PrintLine(e.ErrorCode)
                PrintLine(e.Message != "")
            } finally {
                PrintLine("finally")
            }
            PrintLine("after")
            """, """
            TaskCanceledException
            RUNTIME_ERROR
            true
            finally
            after
            """),

        // 对照：async scope 取消子任务时，等待中的宿主请求不会变成普通失败，子任务直接结束并执行 finally。
        Contract.Ok("CMD-105-SCOPE", "SYN-ERR-004:try_catch_finally_using_await", $$"""
            import Net
            client <- Net.WebApiClient("{{UrlPlaceholder}}")
            client.SetTimeout(5000)
            async func child() {
                try {
                    await client.GetAsync("held")
                    PrintLine("accepted")
                } finally {
                    PrintLine("child finally")
                }
                PrintLine("continued")
            }
            async func fail() {
                await Task.Delay(100)
                throw ValueError("stop")
            }
            async func main() {
                async scope {
                    child()
                    fail()
                }
            }
            try {
                await main()
            } catch e {
                PrintLine(typeof(e))
                PrintLine(e.Message)
            }
            """, """
            child finally
            ValueError
            stop
            """),

        // H-02：宿主异步方法返回的任务在三端都是 Task 语言值，失败任务 .Result 保留宿主异常类型和错误码。
        Contract.Ok("CMD-120-TYPE-RESULT", "API-MOD-253:normal", """
            import Net
            client <- Net.WebApiClient("http://127.0.0.1:1/")
            client.SetTimeout(400)
            pending <- client.GetAsync("x")
            PrintLine(typeof(pending))
            try {
                r <- pending.Result
                PrintLine("accepted")
            } catch e {
                PrintLine(typeof(e))
                PrintLine(e.ErrorCode)
                PrintLine(e.Message.Contains("127.0.0.1:1"))
            }
            """, """
            Task
            HttpRequestException
            RUNTIME_ERROR
            true
            """),

        // H-03：Task.WhenAll / Task.WhenAny 接受宿主任务，结果与语言任务一致。
        Contract.Ok("CMD-121-COMBINE-HOST", "API-STC-002:normal", $$"""
            import Net
            client <- Net.WebApiClient("{{UrlPlaceholder}}")
            t1 <- client.GetAsync("a")
            t2 <- client.GetAsync("b")
            all <- await Task.WhenAll([t1, t2])
            PrintLine(all.Count())
            PrintLine(all[0].Content)
            PrintLine(all[1].Content)
            doneTask <- client.GetAsync("done")
            await doneTask
            slow <- client.GetAsync("held")
            winner <- await Task.WhenAny([slow, doneTask])
            PrintLine(winner.Content)
            await client.GetAsync("release")
            heldResponse <- await slow
            PrintLine(heldResponse.Content)
            """, """
            2
            a
            b
            done
            held
            """).Also("API-STC-003:normal", "API-MOD-253:normal"),

        // R15/H-04：宿主任务超时后读取 .Result 报 OPERATION_CANCELLED_ERROR，并保留宿主异常原消息。
        Contract.Ok("CMD-141-HOST-TIMEOUT-RESULT", "API-MOD-253:normal", $$"""
            import Net
            client <- Net.WebApiClient("{{UrlPlaceholder}}")
            client.SetTimeout(300)
            pending <- client.GetAsync("held")
            try {
                r <- pending.Result
                PrintLine("accepted")
            } catch e {
                PrintLine(typeof(e))
                PrintLine(e.ErrorCode)
                PrintLine(e.Message.Contains("canceled"))
            }
            releaseClient <- Net.WebApiClient("{{UrlPlaceholder}}")
            await releaseClient.GetAsync("release")
            """, """
            OperationCancelledError
            OPERATION_CANCELLED_ERROR
            true
            """)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    public static IEnumerable<object[]> HostCaseData() => ConformanceHarness.CaseRows(HostCases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Adjudicated(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Theory]
    [MemberData(nameof(HostCaseData))]
    public void HostTasks(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        using var server = new GatedServer();
        ConformanceHarness.Verify(caseDef with
        {
            SourceCode = caseDef.SourceCode
                .Replace(UrlPlaceholder, $"http://127.0.0.1:{server.Port}/")
                .Replace("18080", server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture))
        });
    }

    /// <summary>回环 HTTP 服务：正文为请求路径，<c>/held</c> 等到 <c>/release</c> 到达后才响应。</summary>
    private sealed class GatedServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly SemaphoreSlim _gate = new(0);

        public GatedServer()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = AcceptAsync();
        }

        public int Port { get; }

        public void Dispose() => _listener.Stop();

        private async Task AcceptAsync()
        {
            try
            {
                while (true) _ = RespondAsync(await _listener.AcceptTcpClientAsync());
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
            {
                // 测试结束，停止监听。
            }
        }

        private async Task RespondAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
                    if (await reader.ReadLineAsync() is not { } request) return;
                    while (!string.IsNullOrEmpty(await reader.ReadLineAsync()))
                    {
                        // 跳过请求头。
                    }

                    var path = request.Split(' ')[1].Trim('/');
                    if (path == "held") await _gate.WaitAsync();
                    if (path == "release") _gate.Release();
                    await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 200 OK\r\nContent-Length: {path.Length}\r\nConnection: close\r\n\r\n{path}"));
                }
                catch (IOException)
                {
                    // 客户端先断开。
                }
            }
        }
    }
}
