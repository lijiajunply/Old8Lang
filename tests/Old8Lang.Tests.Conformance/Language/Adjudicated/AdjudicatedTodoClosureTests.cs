using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Old8Lang.Tests.Conformance.Language.Adjudicated;

/// <summary>
/// 2026-12-29 Todo 遗留问题修复：P0-04 为没有用例编号的条目补登记的契约用例（CMD-119 起）。
/// </summary>
/// <remarks>宿主任务相关用例需要使用回环服务的 <c>CMD-120</c>/<c>CMD-121</c> 放在
/// <see cref="AdjudicatedAsyncAndCallbackTests.HostCases"/> 中。</remarks>
[Trait("Category", "Conformance")]
public class AdjudicatedTodoClosureTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        // A-02：不可变列表 SetItem 写入 null 保留 null，不把原列表改坏。
        Contract.Ok("CMD-119-IMMUTABLE-NULL", "API-INS-432:return_value_and_type", """
            a <- {1, 2}.ToImmutableList()
            b <- a.SetItem(0, null)
            PrintLine(b[0])
            PrintLine(typeof(b[0]))
            PrintLine(a)
            """, """
            null
            Null
            [1, 2]
            """),

        Contract.Ok("CMD-119-IMMUTABLE-NONNULL", "API-INS-432:boundary", """
            a:list<int> <- {1, 2}
            b <- a.ToImmutableList().SetItem(0, null)
            PrintLine(b[0])
            PrintLine(typeof(b[0]))
            PrintLine(a)
            """, """
            0
            Int
            [1, 2]
            """),

        Cmd122SourceCase(),

        // D-17：VM Map(5) 不再把整数当函数索引，三端报同一种错误。
        Contract.Ok("CMD-123-MAP-INT", "API-INS-143:normal", """
            try { PrintLine({1, 2}.Map(5)) } catch e { PrintLine(e.ErrorCode) }
            """, "INVALID_OPERATION_ERROR"),

        // I-01：无实参语句调用报错行号指向调用行，而不是上一行或 0。
        Contract.Error("CMD-124-NOARG-LINE", "API-GLB-001:invalid_args_negative", """
            x <- 1
            ParallelMap()
            """, code: "ARGUMENT_ERROR", line: 2),

        // I-04：函数类型变量直接调用时实参数量错误报 ARGUMENT_ERROR。
        Contract.Ok("CMD-125-FNTYPE-ARITY", "SYN-FN-009:normal", """
            square:(int) -> int <- (x) -> x
            try { square(1, 2) } catch e { PrintLine(e.ErrorCode) }
            """, "ARGUMENT_ERROR"),

        // D-13：字典 as 类写入错误类型统一 TYPE_ERROR（覆盖字面量、无初值、非字面量字段与 object 形参）。
        Contract.Ok("CMD-126-DICT-AS-CLASS", "SYN-MOD-006:dict_to_class_conversion", """
            class Pt { public x:int <- 0 }
            class NoInit { public x:int }
            func mk():int { return 1 }
            class Dyn { public x:int <- mk() }
            func castAsEmpty(o:object) {
                try { p <- o as NoInit } catch e { PrintLine(e.ErrorCode) }
            }
            try { a <- {"x": "s"} as Pt } catch e { PrintLine(e.ErrorCode) }
            try { b <- {"x": "s"} as NoInit } catch e { PrintLine(e.ErrorCode) }
            try { c <- {"x": "s"} as Dyn } catch e { PrintLine(e.ErrorCode) }
            castAsEmpty({"x": "s"})
            """, """
            TYPE_ERROR
            TYPE_ERROR
            TYPE_ERROR
            TYPE_ERROR
            """),

        // D-03：double 字段接收整数并按 double 运算。
        Contract.Ok("CMD-127-DOUBLE-FIELD", "SYN-OOP-001:normal", """
            class Probe { public x:double <- 0.0 }
            p <- Probe()
            p.x <- 3
            PrintLine(p.x / 2)
            """, "1.5"),

        // E-08：解释器生成器内的具名局部函数读取外层形参。
        Contract.Ok("CMD-128-GEN-LOCAL", "SYN-PAT-006:normal", """
            func gen(n:int) {
                func add(x:int) { return n + x }
                yield add(1)
            }
            for v in gen(2) { PrintLine(v) }
            """, "3"),

        // G-02：using 释放时写入全局变量可见、只执行一次，且释放异常对外传播并取代块体异常（R4）。
        Contract.Ok("CMD-129-USING-GLOBAL", "SYN-ERR-002:dispose_on_normal_and_exception", """
            class R {
                public func dispose() {
                    disposed <- 1
                    count <- count + 1
                }
            }
            class Throwing {
                public func dispose() {
                    throw ValueError("dispose-fail")
                }
            }
            disposed <- 0
            count <- 0
            using r <- R() {
                PrintLine("body")
            }
            PrintLine("disposed:" + disposed.ToStr() + "/count:" + count.ToStr())
            try {
                using bad <- Throwing() {
                    PrintLine("before-throw")
                }
            } catch e {
                PrintLine(e.ErrorCode)
            }
            try {
                using bad2 <- Throwing() {
                    throw KeyError("body-fail")
                }
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            body
            disposed:1/count:1
            before-throw
            VALUE_ERROR
            VALUE_ERROR
            """),

        // I-05：IL 内置函数参数个数不足时三端报 ARGUMENT_ERROR。
        Contract.Ok("CMD-130-BUILTIN-ARITY", "API-GLB-001:invalid_args_negative", """
            try { ParallelMap() } catch e { PrintLine(e.ErrorCode) }
            """, "ARGUMENT_ERROR"),

        // D-08：IL 非原生存储字段的动态写入也校验类型（无初值、非字面量初值与 object 形参接收者）。
        Contract.Ok("CMD-131-FIELD-WRITE", "SYN-OOP-001:normal", """
            class P { public x:int <- 1 }
            class NoInit { public x:int }
            func mk():int { return 2 }
            class Dyn { public x:int <- mk() }
            func write(o:object) {
                try { o.x <- "s" } catch e { PrintLine(e.ErrorCode) }
            }
            p <- P()
            try { o <- p; o.x <- "s" } catch e { PrintLine(e.ErrorCode) }
            write(P())
            write(NoInit())
            write(Dyn())
            """, """
            TYPE_ERROR
            TYPE_ERROR
            TYPE_ERROR
            TYPE_ERROR
            """),

        // E-04：VM lambda 返回包含外层变量的数组。
        Contract.Ok("CMD-132-LAMBDA-ARRAY", "SYN-FN-002:normal", """
            func make() {
                p <- 1
                q <- () -> [p, 2]
                return q()
            }
            PrintLine(make())
            """, "[1, 2]"),

        // D-16：VM 回调入口统一校验形参类型注解。
        Contract.Ok("CMD-133-CALLBACK-PARAM", "SYN-FN-009:callback_validation", """
            func need(x:int):int { return x }
            try { PrintLine({1, 2}.Map(need)) } catch e { PrintLine(e.ErrorCode) }
            try { PrintLine({1, 2}.Map((x:string) -> "s")) } catch e { PrintLine(e.ErrorCode) }
            """, """
            [1, 2]
            TYPE_ERROR
            """),

        // G-10：VM 异步生成器提前关闭时不能吞掉清理阶段的异常。
        Contract.Ok("CMD-134-ASYNC-GEN-CLOSE", "SYN-ERR-005:early_break_cleanup", """
            async func prod() {
                try {
                    yield 1
                    yield 2
                } finally {
                    throw ValueError("cleanup")
                }
            }
            async func main() {
                try {
                    async for v in prod() { break }
                    PrintLine("no-error")
                } catch e {
                    PrintLine(e.ErrorCode)
                }
            }
            await main()
            """, "VALUE_ERROR"),

        // C-06：字符串变量 x++ 报 INVALID_OPERATION_ERROR。
        Contract.Ok("CMD-135-STRING-INC", "SYN-OP-004:non_numeric_negative", """
            x <- "s"
            try { x++ } catch e { PrintLine(e.ErrorCode) }
            """, "INVALID_OPERATION_ERROR"),

        // E-10：解释器 lambda 块体中的 yield 与普通生成器一致。
        Contract.Ok("CMD-136-LAMBDA-YIELD", "SYN-PAT-006:normal", """
            f <- () -> { yield 1; yield 2 }
            for v in f() { PrintLine(v) }
            """, """
            1
            2
            """).Also("SYN-FN-002:expr_and_block_body"),

        // I-06：缺失扩展方法与未重载运算符分别报 ATTRIBUTE_ERROR / INVALID_OPERATION_ERROR。
        Contract.Ok("CMD-137-MISSING-MEMBER", "SYN-FN-006:negative", """
            try { PrintLine(4.Let((x) -> x + 1)) } catch e { PrintLine(e.ErrorCode) }
            class C { public x:int <- 1 }
            c <- C()
            try { PrintLine(c + c) } catch e { PrintLine(e.ErrorCode) }
            """, """
            ATTRIBUTE_ERROR
            INVALID_OPERATION_ERROR
            """).Also("SYN-OOP-006:negative"),

        // H-07：IL 宿主回调签名校验支持逐参默认值，并拒绝生成器与错误实参数量。
        Contract.Ok("CMD-138-IL-CALLBACK-SIG", "API-MOD-249:normal", """
            import Net
            c <- Net.WebSocketClient("ws://127.0.0.1:1/")
            c.SetTextMessageReceivedHandler((m, extra <- 5) -> { PrintLine(m) })
            PrintLine("accepted")
            func gen(m) { yield m }
            try {
                c.SetTextMessageReceivedHandler(gen)
                PrintLine("gen-accepted")
            } catch e {
                PrintLine(e.ErrorCode)
            }
            try {
                c.SetTextMessageReceivedHandler((a, b) -> { PrintLine(a) })
                PrintLine("arity-accepted")
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            accepted
            ARGUMENT_ERROR
            ARGUMENT_ERROR
            """).Also("SYN-FN-009:callback_validation"),

        // H-06：VM 宿主实例方法支持乱序与可选命名实参，并断言参数确实生效。
        Contract.Ok("CMD-139-HOST-NAMED", "API-MOD-228:normal", """
            import Net
            c <- Net.HttpWebClient()
            c.SetTimeout(milliseconds: 20000)
            PrintLine(c.GetUnderlyingClient().Timeout.ToString())
            c.AddDefaultHeader(value: "abc", name: "X-Token")
            c.RemoveDefaultHeader(name: "X-Token")
            c.AddDefaultHeader(value: "abc", name: "X-Token")
            r <- await c.PostAsync(content: "x", url: "{{UrlPlaceholder}}type", contentType: "text/plain")
            PrintLine(r.Content)
            try {
                await c.PostAsync(content: "x", url: "http://[")
            } catch e {
                PrintLine("post:" + e.ErrorCode)
            }
            """, """
            00:00:20
            POST /type [abc] x <text/plain; charset=utf-8>
            post:RUNTIME_ERROR
            """).Also("API-MOD-219:normal"),

        // G-03/R3：回调抛出的字符串在三端按原值传播，不泄漏宿主包装类型。
        Contract.Ok("CMD-140-RAW-THROW", "SYN-ERR-001:propagation_contexts", """
            t <- Task.Run(() -> { throw "lambda-fail" })
            try { await t } catch e { PrintLine(typeof(e)); PrintLine(e.ToStr()) }
            xs <- {1, 2}
            try { xs.Filter((x) -> { if x == 2 { throw "filter-fail" }; return true }) } catch e { PrintLine(typeof(e)); PrintLine(e.ToStr()) }
            """, """
            String
            lambda-fail
            String
            filter-fail
            """)
    ];

    private static ConformanceCase Cmd122SourceCase()
    {
        var baseCase = Contract.Error("CMD-122-MODULE-SOURCE", "SYN-MOD-001:normal", """
            import "./helper.old8"
            // main-context-MARKER-7f
            unknownName()
            """, code: "NAME_ERROR", line: 3);
        return baseCase with
        {
            SupportFiles = new Dictionary<string, string>
            {
                ["helper.old8"] = "func helper():int { return 1 }"
            },
            CommonExpectation = ModeExpectation.ExpectError(
                ExecutionStage.Execute,
                errorCode: "NAME_ERROR",
                expectedLine: 3,
                messageContains: ["main-context-MARKER-7f"])
        };
    }

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void TodoClosure(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        if (caseId == "CMD-139-HOST-NAMED")
        {
            using var server = new HeaderEchoServer();
            ConformanceHarness.Verify(caseDef with
            {
                SourceCode = caseDef.SourceCode.Replace("{{UrlPlaceholder}}",
                    $"http://127.0.0.1:{server.Port}/")
            });
            return;
        }

        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>回显请求方法、路径、X-Token 与 Content-Type，用于断言命名参数重排结果。</summary>
    private sealed class HeaderEchoServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public HeaderEchoServer()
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
                while (true)
                {
                    var client = await _listener.AcceptTcpClientAsync();
                    _ = RespondAsync(client);
                }
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
            {
                // 测试结束，停止监听。
            }
        }

        private static async Task RespondAsync(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync() ?? string.Empty;
                var token = "none";
                var contentType = "none";
                var contentLength = 0;
                while (true)
                {
                    var line = await reader.ReadLineAsync();
                    if (string.IsNullOrEmpty(line)) break;
                    var colon = line.IndexOf(':');
                    if (colon <= 0) continue;
                    var name = line[..colon].Trim();
                    var value = line[(colon + 1)..].Trim();
                    if (name.Equals("X-Token", StringComparison.OrdinalIgnoreCase)) token = value;
                    else if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) contentType = value;
                    else if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                             int.TryParse(value, out var parsed)) contentLength = parsed;
                }

                var bodyChars = new char[contentLength];
                var read = 0;
                while (read < contentLength)
                {
                    var count = await reader.ReadAsync(bodyChars, read, contentLength - read);
                    if (count <= 0) break;
                    read += count;
                }

                var body = new string(bodyChars, 0, read);
                var parts = requestLine.Split(' ');
                var method = parts.Length > 0 ? parts[0] : string.Empty;
                var path = parts.Length > 1 ? parts[1] : string.Empty;
                var payload = Encoding.UTF8.GetBytes($"{method} {path} [{token}] {body} <{contentType}>");
                var header = Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header);
                await stream.WriteAsync(payload);
                await stream.FlushAsync();
            }
        }
    }
}
