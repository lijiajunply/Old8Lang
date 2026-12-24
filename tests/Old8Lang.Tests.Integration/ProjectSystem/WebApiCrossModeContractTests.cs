using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Old8Lang.Modules.Official;
using Old8Lang.NetLib;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// 自定义脚本跨模式 HTTP 语义验收：请求/响应契约、错误隔离、注册校验与模块闭包。
/// </summary>
[Trait("Category", "PerformanceSmoke")]
public class WebApiCrossModeContractTests : IDisposable
{
    private readonly string _tempDir;
    private readonly WebApiCliHarness _harness;

    public WebApiCrossModeContractTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"old8_webapi_contract_{Guid.NewGuid():N}");
        var templatesHome = Path.Combine(_tempDir, ".templates-home");
        Directory.CreateDirectory(_tempDir);
        Directory.CreateDirectory(templatesHome);
        _harness = new WebApiCliHarness(templatesHome);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略临时目录清理错误。
        }
    }

    [Fact]
    public void H04_RequestObjectExposesOnlySafeSurface()
    {
        var properties = typeof(WebApiRequest)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["Body", "ContentType", "Method", "Path"], properties);

        var publicFields = typeof(WebApiRequest)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        Assert.Empty(publicFields);

        var forbidden = typeof(WebApiRequest).GetMembers()
            .Where(m => m.Name.Contains("Listener", StringComparison.OrdinalIgnoreCase)
                        || m.Name.Contains("Host", StringComparison.OrdinalIgnoreCase)
                        || m.Name.Contains("Context", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(forbidden);
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public async Task H03_To_H09_And_B01_B02_ContractAcrossModes(string mode)
    {
        var workDir = CreateSubDir($"contract-{mode.TrimStart('-')}");
        Directory.CreateDirectory(Path.Combine(workDir, "lib"));
        File.WriteAllText(Path.Combine(workDir, "lib", "config.old8"), """
            Secret <- "module-only-secret"

            func GetModuleSecret() {
                return Secret
            }
            """);

        var args = new[] { mode, "server.old8" };
        await _harness.WithListeningServerAsync(
            workDir,
            port =>
            {
                File.WriteAllText(Path.Combine(workDir, "server.old8"), BuildContractScript(port));
                return args;
            },
            async (listeningPort, _) =>
            {
                await VerifyContractAsync(listeningPort);
                return true;
            },
            readyTimeout: TimeSpan.FromSeconds(25));
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public async Task B01_TwoServerInstancesStayIsolated_IncludingModuleConstant(string mode)
    {
        var workDir = CreateSubDir($"b01-{mode.TrimStart('-')}");
        var portA = WebApiHttpServer.FindAvailableLoopbackPort();
        var portB = WebApiHttpServer.FindAvailableLoopbackPort();
        while (portB == portA)
        {
            portB = WebApiHttpServer.FindAvailableLoopbackPort();
        }

        File.WriteAllText(Path.Combine(workDir, "secret.old8"), """
            ModuleToken <- "token-from-module"

            func ReadModuleToken() {
                return ModuleToken
            }
            """);
        File.WriteAllText(Path.Combine(workDir, "two-servers.old8"), BuildTwoServersScript(portA, portB));

        var process = await _harness.StartListeningAtAsync(
            workDir,
            [mode, "two-servers.old8"],
            portA,
            readyTimeout: TimeSpan.FromSeconds(25));
        try
        {
            using var http = CreateClient();

            using (var first = JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{portA}/count")))
            {
                Assert.Equal(1, first.RootElement.GetProperty("count").GetInt32());
                Assert.Equal("token-from-module", first.RootElement.GetProperty("token").GetString());
            }

            using (var second = JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{portA}/count")))
            {
                Assert.Equal(2, second.RootElement.GetProperty("count").GetInt32());
            }

            var switchResponse = await http.GetAsync($"http://127.0.0.1:{portA}/switch");
            Assert.Equal(HttpStatusCode.OK, switchResponse.StatusCode);

            await WaitUntilHealthyAsync(portB, TimeSpan.FromSeconds(15));
            await AssertNotListeningAsync(portA);

            using (var onB = JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{portB}/count")))
            {
                Assert.Equal(1, onB.RootElement.GetProperty("count").GetInt32());
                Assert.Equal("token-from-module", onB.RootElement.GetProperty("token").GetString());
            }

            await process.SendInterruptAsync();
            var exit = await process.WaitForExitAsync(TimeSpan.FromSeconds(15));
            Assert.True(exit.ExitCode == 0, exit.StandardOutput + "\n" + exit.StandardError);
        }
        finally
        {
            await process.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("-f", "INVALID_OPERATION_ERROR")]
    [InlineData("-il", "INVALID_OPERATION_ERROR")]
    [InlineData("-vm", "INVALID_OPERATION_ERROR")]
    public async Task B02_DuplicateRegistration_FailsAtRegistrationPoint(string mode, string expectedCode)
    {
        var workDir = CreateSubDir($"b02-dup-{mode.TrimStart('-')}");
        File.WriteAllText(Path.Combine(workDir, "dup.old8"), """
            import "Net"
            app <- Net.WebApiServer()
            func Handler(req) {
                return {"ok": true}
            }
            app.Get("/dup", Handler)
            app.Get("/dup", Handler)
            """);

        var result = await _harness.RunAsync(workDir, [mode, "dup.old8"]);
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(expectedCode, Combined(result));
        Assert.Contains("5", Combined(result));
    }

    [Theory]
    [InlineData("-f", "line")]
    [InlineData("-il", "line")]
    [InlineData("-vm", "line")]
    public async Task B02_InvalidHandlerTypeAndSignature_FailAtRegistrationPoint(string mode, string _)
    {
        var workDir = CreateSubDir($"b02-invalid-{mode.TrimStart('-')}");
        File.WriteAllText(Path.Combine(workDir, "bad-type.old8"), """
            import "Net"
            app <- Net.WebApiServer()
            app.Get("/bad", 123)
            """);
        var badType = await _harness.RunAsync(workDir, [mode, "bad-type.old8"]);
        Assert.NotEqual(0, badType.ExitCode);
        Assert.Contains("ARGUMENT_ERROR", Combined(badType));
        Assert.Contains("3", Combined(badType));

        File.WriteAllText(Path.Combine(workDir, "bad-signature.old8"), """
            import "Net"
            app <- Net.WebApiServer()
            func TwoArgs(a, b) {
                return b
            }
            app.Get("/bad", TwoArgs)
            """);
        var badSignature = await _harness.RunAsync(workDir, [mode, "bad-signature.old8"]);
        Assert.NotEqual(0, badSignature.ExitCode);
        Assert.Contains("ARGUMENT_ERROR", Combined(badSignature));
        Assert.Contains("6", Combined(badSignature));
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public async Task B02_AsyncHandler_IsRejectedAtRegistrationPoint(string mode)
    {
        var workDir = CreateSubDir($"b02-async-{mode.TrimStart('-')}");
        File.WriteAllText(Path.Combine(workDir, "async-route.old8"), """
            import "Net"
            async func Named(req) {
                return "ok"
            }
            app <- Net.WebApiServer()
            try {
                app.Get("/lambda", async (req) -> { return "ok" })
                PrintLine("lambda accepted")
            } catch e {
                PrintLine("lambda=" + e.ErrorCode)
            }
            try {
                app.Post("/named", Named)
                PrintLine("named accepted")
            } catch e {
                PrintLine("named=" + e.ErrorCode)
            }
            app.Get("/sync", (req) -> { return "ok" })
            PrintLine("sync accepted")
            """);

        var result = await _harness.RunAsync(workDir, [mode, "async-route.old8"]);
        Assert.Equal(0, result.ExitCode);
        var output = Combined(result);
        Assert.Contains("lambda=ARGUMENT_ERROR", output);
        Assert.Contains("named=ARGUMENT_ERROR", output);
        Assert.Contains("sync accepted", output);
    }

    private static async Task VerifyContractAsync(int port)
    {
        using var http = CreateClient();
        var baseUri = $"http://127.0.0.1:{port}";

        // H03：结构化回显与媒体类型变体。
        var echoPayload = """
            {
              "中文": "值",
              "escaped": "line\nquote\"tab\t",
              "int": 42,
              "decimal": 1.5,
              "flag": true,
              "nothing": null,
              "nested": {"inner": [1, 2, {"deep": "x"}]},
              "array": [10, 20, 30]
            }
            """;
        var expected = JsonNode.Parse(echoPayload)!;
        foreach (var contentType in new[]
                 {
                     "application/json",
                     "application/json; charset=utf-8",
                     "application/vnd.old8+json",
                     "application/problem+json; charset=utf-8"
                 })
        {
            using var content = new StringContent(echoPayload, Encoding.UTF8);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            var response = await http.PostAsync($"{baseUri}/echo", content);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            var actual = JsonNode.Parse(await response.Content.ReadAsStringAsync());
            Assert.True(JsonNode.DeepEquals(expected, actual),
                $"回显结构不一致（{contentType}）：\n期望: {expected}\n实际: {actual}");
        }

        // H04：请求四属性 + Json 读取/修改 + 二次请求隔离。
        using (var content = new StringContent("raw-body-中文", Encoding.UTF8))
        {
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("text/plain; charset=utf-8");
            var metaResp = await http.PostAsync($"{baseUri}/echo-meta", content);
            Assert.Equal(HttpStatusCode.OK, metaResp.StatusCode);
            using var meta = JsonDocument.Parse(await metaResp.Content.ReadAsStringAsync());
            Assert.Equal("POST", meta.RootElement.GetProperty("method").GetString());
            Assert.Equal("/echo-meta", meta.RootElement.GetProperty("path").GetString());
            Assert.Equal("text/plain; charset=utf-8", meta.RootElement.GetProperty("contentType").GetString());
            Assert.Equal("raw-body-中文", meta.RootElement.GetProperty("body").GetString());
        }

        var mutateFirst = await PostJsonAsync(http, $"{baseUri}/mutate", """{"nested":{"a":1},"value":"first"}""");
        Assert.Equal(HttpStatusCode.OK, mutateFirst.StatusCode);
        using (var doc = JsonDocument.Parse(await mutateFirst.Content.ReadAsStringAsync()))
        {
            Assert.Equal("yes", doc.RootElement.GetProperty("added").GetString());
            Assert.True(doc.RootElement.GetProperty("nested").GetProperty("mutated").GetBoolean());
            Assert.Equal("first", doc.RootElement.GetProperty("value").GetString());
        }

        var mutateSecond = await PostJsonAsync(http, $"{baseUri}/mutate", """{"other":2}""");
        Assert.Equal(HttpStatusCode.OK, mutateSecond.StatusCode);
        using (var doc = JsonDocument.Parse(await mutateSecond.Content.ReadAsStringAsync()))
        {
            Assert.Equal(2, doc.RootElement.GetProperty("other").GetInt32());
            Assert.Equal("yes", doc.RootElement.GetProperty("added").GetString());
            Assert.False(doc.RootElement.TryGetProperty("nested", out _));
            Assert.False(doc.RootElement.TryGetProperty("value", out _));
        }

        // H05：非法请求体、媒体类型与嵌套深度边界。
        await AssertHttpErrorAsync(http, await http.PostAsync($"{baseUri}/echo",
            new StringContent("", Encoding.UTF8, "application/json")), 400);
        await AssertHttpErrorAsync(http, await http.PostAsync($"{baseUri}/echo",
            new StringContent("{broken", Encoding.UTF8, "application/json")), 400);
        await AssertHttpErrorAsync(http, await http.PostAsync($"{baseUri}/echo",
            new StringContent("[1,2,3]", Encoding.UTF8, "application/json")), 400);
        await AssertHttpErrorAsync(http, await http.PostAsync($"{baseUri}/echo",
            new StringContent("42", Encoding.UTF8, "application/json")), 400);

        var noContentType = new ByteArrayContent(Encoding.UTF8.GetBytes("""{"value":1}"""));
        await AssertHttpErrorAsync(http, await http.PostAsync($"{baseUri}/echo", noContentType), 415);
        await AssertHttpErrorAsync(http, await http.PostAsync($"{baseUri}/echo",
            new StringContent("""{"value":1}""", Encoding.UTF8, "text/plain")), 415);

        var depth32Body = BuildNestedJson(32);
        var depth32 = await PostJsonAsync(http, $"{baseUri}/echo", depth32Body);
        Assert.Equal(HttpStatusCode.OK, depth32.StatusCode);
        var depth32Response = JsonNode.Parse(await depth32.Content.ReadAsStringAsync());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(depth32Body)!, depth32Response));

        var depth33Body = BuildNestedJson(33);
        await AssertHttpErrorAsync(http, await PostJsonAsync(http, $"{baseUri}/echo", depth33Body), 400);

        // 紧接合法请求仍然成功。
        var recoveredEcho = await PostJsonAsync(http, $"{baseUri}/echo", """{"recovered":true}""");
        Assert.Equal(HttpStatusCode.OK, recoveredEcho.StatusCode);

        // H06：404、405 Allow、同路径 GET/POST 不同处理器。
        await AssertHttpErrorAsync(http, await http.GetAsync($"{baseUri}/missing"), 404);
        var methodNotAllowed = await http.PostAsync($"{baseUri}/health", new StringContent(""));
        await AssertHttpErrorAsync(http, methodNotAllowed, 405);
        Assert.Contains("GET", methodNotAllowed.Content.Headers.Allow);

        using (var getCount = JsonDocument.Parse(await http.GetStringAsync($"{baseUri}/count")))
        {
            Assert.Equal(1, getCount.RootElement.GetProperty("count").GetInt32());
        }

        var postCount = await http.PostAsync($"{baseUri}/count", new StringContent(""));
        Assert.Equal(HttpStatusCode.OK, postCount.StatusCode);
        using (var postDoc = JsonDocument.Parse(await postCount.Content.ReadAsStringAsync()))
        {
            Assert.True(postDoc.RootElement.GetProperty("post").GetBoolean());
        }

        // H07：恰好 1 MiB 与超出 1 字节、固定长度与分块。
        var exactBody = BuildJsonOfExactBytes(WebApiHttpServer.DefaultMaxRequestBodyBytes);
        var overBody = BuildJsonOfExactBytes(WebApiHttpServer.DefaultMaxRequestBodyBytes + 1);

        var exactFixed = await PostBytesAsync(http, $"{baseUri}/echo-count", exactBody, chunked: false);
        Assert.Equal(HttpStatusCode.OK, exactFixed.StatusCode);
        var exactChunked = await PostBytesAsync(http, $"{baseUri}/echo-count", exactBody, chunked: true);
        Assert.Equal(HttpStatusCode.OK, exactChunked.StatusCode);

        using (var entered = JsonDocument.Parse(await http.GetStringAsync($"{baseUri}/entered")))
        {
            Assert.Equal(2, entered.RootElement.GetProperty("count").GetInt32());
        }

        await AssertHttpErrorAsync(http,
            await PostBytesAsync(http, $"{baseUri}/echo-count", overBody, chunked: false), 413);
        await AssertHttpErrorAsync(http,
            await PostBytesAsync(http, $"{baseUri}/echo-count", overBody, chunked: true), 413);

        using (var entered = JsonDocument.Parse(await http.GetStringAsync($"{baseUri}/entered")))
        {
            Assert.Equal(2, entered.RootElement.GetProperty("count").GetInt32());
        }

        // H08：各类返回值的响应形态、共享子树与响应深度。
        await AssertNoContentAsync(http, $"{baseUri}/resp/null");
        await AssertNoContentAsync(http, $"{baseUri}/resp/void");

        var textResp = await http.GetAsync($"{baseUri}/resp/text");
        Assert.Equal(HttpStatusCode.OK, textResp.StatusCode);
        Assert.Equal("text/plain", textResp.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", textResp.Content.Headers.ContentType?.CharSet);
        Assert.Equal("hello 世界", await textResp.Content.ReadAsStringAsync());

        Assert.Equal(42, JsonNode.Parse(await http.GetStringAsync($"{baseUri}/resp/number"))!.GetValue<int>());
        Assert.True(JsonNode.Parse(await http.GetStringAsync($"{baseUri}/resp/bool"))!.GetValue<bool>());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("[1,2,3]"),
            JsonNode.Parse(await http.GetStringAsync($"{baseUri}/resp/list"))));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("[4,5]"),
            JsonNode.Parse(await http.GetStringAsync($"{baseUri}/resp/array"))));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"a":1,"b":"x"}"""),
            JsonNode.Parse(await http.GetStringAsync($"{baseUri}/resp/dict"))));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"a":{"v":1},"b":{"v":1}}"""),
            JsonNode.Parse(await http.GetStringAsync($"{baseUri}/resp/shared"))));

        var deep32 = await http.GetAsync($"{baseUri}/resp/deep32");
        Assert.Equal(HttpStatusCode.OK, deep32.StatusCode);
        await AssertHttpErrorAsync(http, await http.GetAsync($"{baseUri}/resp/deep33"), 500);

        // H09：主动异常、环、非有限数、不支持对象返回通用 500；捕获 Json 错误可主动返回。
        var thrown = await http.GetAsync($"{baseUri}/throw");
        await AssertHttpErrorAsync(http, thrown, 500);
        Assert.DoesNotContain("sensitive-internal-token", await thrown.Content.ReadAsStringAsync());
        await AssertHttpErrorAsync(http, await http.GetAsync($"{baseUri}/cycle"), 500);
        await AssertHttpErrorAsync(http, await http.GetAsync($"{baseUri}/nan"), 500);
        await AssertHttpErrorAsync(http, await http.GetAsync($"{baseUri}/unsupported"), 500);

        var caught = await PostJsonAsync(http, $"{baseUri}/caught-json", "{broken");
        Assert.Equal(HttpStatusCode.OK, caught.StatusCode);
        using (var doc = JsonDocument.Parse(await caught.Content.ReadAsStringAsync()))
        {
            Assert.True(doc.RootElement.GetProperty("caught").GetBoolean());
        }

        var caughtValid = await PostJsonAsync(http, $"{baseUri}/caught-json", """{"ok":1}""");
        Assert.Equal(HttpStatusCode.OK, caughtValid.StatusCode);
        using (var doc = JsonDocument.Parse(await caughtValid.Content.ReadAsStringAsync()))
        {
            Assert.False(doc.RootElement.GetProperty("caught").GetBoolean());
            Assert.Equal(1, doc.RootElement.GetProperty("value").GetProperty("ok").GetInt32());
        }

        var healthAfterErrors = await http.GetAsync($"{baseUri}/health");
        Assert.Equal(HttpStatusCode.OK, healthAfterErrors.StatusCode);

        // B01：计数 → 抛错 → 计数继续递增；导入闭包读取模块专有常量。
        using (var first = JsonDocument.Parse(await http.GetStringAsync($"{baseUri}/count")))
        {
            Assert.Equal(2, first.RootElement.GetProperty("count").GetInt32());
        }

        await AssertHttpErrorAsync(http, await http.GetAsync($"{baseUri}/fail-b01"), 500);
        using (var afterFail = JsonDocument.Parse(await http.GetStringAsync($"{baseUri}/count")))
        {
            Assert.Equal(3, afterFail.RootElement.GetProperty("count").GetInt32());
        }

        for (var i = 0; i < 2; i++)
        {
            using var secretDoc = JsonDocument.Parse(await http.GetStringAsync($"{baseUri}/module-secret"));
            Assert.Equal("module-only-secret", secretDoc.RootElement.GetProperty("secret").GetString());
        }

        // B02：具名函数与捕获 lambda 各调用一次；运行期再注册被拒绝且路由表保持冻结。
        using (var named = JsonDocument.Parse(await http.GetStringAsync($"{baseUri}/named")))
        {
            Assert.Equal("named", named.RootElement.GetProperty("handler").GetString());
        }

        using (var closure1 = JsonDocument.Parse(await http.GetStringAsync($"{baseUri}/closure")))
        {
            Assert.Equal(1, closure1.RootElement.GetProperty("hits").GetInt32());
            Assert.Equal("module-only-secret", closure1.RootElement.GetProperty("secret").GetString());
        }

        using (var closure2 = JsonDocument.Parse(await http.GetStringAsync($"{baseUri}/closure")))
        {
            Assert.Equal(2, closure2.RootElement.GetProperty("hits").GetInt32());
        }

        using (var late = JsonDocument.Parse(await http.GetStringAsync($"{baseUri}/register-late")))
        {
            Assert.False(late.RootElement.GetProperty("registered").GetBoolean());
        }

        await AssertHttpErrorAsync(http, await http.GetAsync($"{baseUri}/late-added"), 404);
        var finalHealth = await http.GetAsync($"{baseUri}/health");
        Assert.Equal(HttpStatusCode.OK, finalHealth.StatusCode);
    }

    private static string BuildContractScript(int port) => $$"""
        import "Net"
        import "./lib/config.old8"

        entered <- 0
        count <- 0
        closureHits <- 0
        app <- Net.WebApiServer()

        func NamedHandler(req) {
            return {"handler": "named"}
        }

        func VoidHandler(req) {
            nothing <- 1
        }

        func BuildDepth(n) {
            current <- {"leaf": 1}
            i <- 0
            while i < n {
                current <- {"next": current}
                i <- i + 1
            }
            return current
        }

        func EchoCountHandler(req) {
            entered <- entered + 1
            return req.Json()
        }

        func CaughtJsonHandler(req) {
            try {
                parsed <- req.Json()
                return {"caught": false, "value": parsed}
            } catch e {
                return {"caught": true}
            }
        }

        app.Post("/echo", (req) -> {
            return req.Json()
        })
        app.Post("/echo-meta", (req) -> {
            return {"method": req.Method, "path": req.Path, "contentType": req.ContentType, "body": req.Body}
        })
        app.Post("/mutate", (req) -> {
            data <- req.Json()
            data["added"] <- "yes"
            try {
                data["nested"]["mutated"] <- true
            } catch e {
            }
            return data
        })
        app.Post("/echo-count", EchoCountHandler)
        app.Post("/caught-json", CaughtJsonHandler)

        app.Get("/health", (req) -> {
            return {"status": "ok"}
        })
        app.Get("/entered", (req) -> {
            return {"count": entered}
        })
        app.Get("/resp/null", (req) -> {
            return null
        })
        app.Get("/resp/void", VoidHandler)
        app.Get("/resp/text", (req) -> {
            return "hello 世界"
        })
        app.Get("/resp/number", (req) -> {
            return 42
        })
        app.Get("/resp/bool", (req) -> {
            return true
        })
        app.Get("/resp/list", (req) -> {
            return {1, 2, 3}
        })
        app.Get("/resp/array", (req) -> {
            return [4, 5]
        })
        app.Get("/resp/dict", (req) -> {
            return {"a": 1, "b": "x"}
        })
        app.Get("/resp/shared", (req) -> {
            leaf <- {"v": 1}
            return {"a": leaf, "b": leaf}
        })
        app.Get("/resp/deep32", (req) -> {
            return BuildDepth(31)
        })
        app.Get("/resp/deep33", (req) -> {
            return BuildDepth(32)
        })
        app.Get("/throw", (req) -> {
            throw "sensitive-internal-token"
        })
        app.Get("/cycle", (req) -> {
            loop <- {"name": "loop"}
            loop["self"] <- loop
            return loop
        })
        app.Get("/nan", (req) -> {
            big <- "1e308".ToDouble()
            return big * 10.0
        })
        app.Get("/unsupported", (req) -> {
            return () -> {
                return 1
            }
        })
        app.Get("/module-secret", (req) -> {
            return {"secret": GetModuleSecret()}
        })
        app.Get("/named", NamedHandler)
        app.Get("/closure", (req) -> {
            closureHits <- closureHits + 1
            return {"hits": closureHits, "secret": GetModuleSecret()}
        })
        app.Get("/count", (req) -> {
            count <- count + 1
            return {"count": count}
        })
        app.Post("/count", (req) -> {
            return {"post": true}
        })
        app.Get("/fail-b01", (req) -> {
            throw "b01-failure"
        })
        app.Get("/register-late", (req) -> {
            try {
                app.Get("/late-added", NamedHandler)
                return {"registered": true}
            } catch e {
                return {"registered": false}
            }
        })
        app.Get("/stop", (req) -> {
            app.Stop()
            return {"stopping": true}
        })

        app.Run("127.0.0.1", {{port}})
        """;

    private static string BuildTwoServersScript(int portA, int portB) => $$"""
        import "Net"
        import "./secret.old8"

        appA <- Net.WebApiServer()
        appB <- Net.WebApiServer()
        countA <- 0
        countB <- 0

        appA.Get("/count", (req) -> {
            countA <- countA + 1
            return {"count": countA, "token": ReadModuleToken()}
        })
        appA.Get("/health", (req) -> {
            return {"status": "ok"}
        })
        appA.Get("/switch", (req) -> {
            appA.Stop()
            return {"switching": true}
        })
        appB.Get("/health", (req) -> {
            return {"status": "ok"}
        })
        appB.Get("/count", (req) -> {
            countB <- countB + 1
            return {"count": countB, "token": ReadModuleToken()}
        })

        appA.Run("127.0.0.1", {{portA}})
        appB.Run("127.0.0.1", {{portB}})
        """;

    private static string BuildNestedJson(int containers)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < containers - 1; i++)
        {
            builder.Append("{\"a\":");
        }

        builder.Append("{\"leaf\":1}");
        builder.Append('}', containers - 1);
        return builder.ToString();
    }

    private static string BuildJsonOfExactBytes(int totalBytes)
    {
        const string prefix = "{\"pad\":\"";
        const string suffix = "\"}";
        var paddingLength = totalBytes - prefix.Length - suffix.Length;
        return prefix + new string('a', paddingLength) + suffix;
    }

    private static async Task<HttpResponseMessage> PostJsonAsync(HttpClient http, string uri, string json) =>
        await http.PostAsync(uri, new StringContent(json, Encoding.UTF8, "application/json"));

    private static async Task<HttpResponseMessage> PostBytesAsync(
        HttpClient http,
        string uri,
        string payload,
        bool chunked)
    {
        var bytes = Encoding.UTF8.GetBytes(payload);
        HttpContent content;
        if (chunked)
        {
            content = new StreamContent(new MemoryStream(bytes));
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");
        }
        else
        {
            content = new ByteArrayContent(bytes);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, uri);
        request.Content = content;
        if (chunked)
        {
            request.Headers.TransferEncodingChunked = true;
        }

        return await http.SendAsync(request);
    }

    private static async Task AssertNoContentAsync(HttpClient http, string uri)
    {
        var response = await http.GetAsync(uri);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    private static async Task AssertHttpErrorAsync(
        HttpClient http,
        HttpResponseMessage response,
        int expectedStatus)
    {
        _ = http;
        Assert.Equal(expectedStatus, (int)response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        Assert.True(doc.RootElement.TryGetProperty("error", out var error), $"响应缺少 error 字段: {body}");
        Assert.False(string.IsNullOrWhiteSpace(error.GetString()));
        Assert.DoesNotContain("Exception", body);
    }

    private static HttpClient CreateClient() =>
        new(new SocketsHttpHandler { UseProxy = false })
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

    private static async Task WaitUntilHealthyAsync(int port, TimeSpan timeout)
    {
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        http.Timeout = TimeSpan.FromMilliseconds(500);
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var response = await http.GetAsync($"http://127.0.0.1:{port}/health");
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    return;
                }
            }
            catch (OperationCanceledException caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
            catch (HttpRequestException caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }

            await Task.Delay(50);
        }

        throw new TimeoutException($"服务未在 {timeout.TotalSeconds:0.#} 秒内在端口 {port} 就绪。");
    }

    private static async Task AssertNotListeningAsync(int port)
    {
        using var tcp = new TcpClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (!cts.IsCancellationRequested)
        {
            try
            {
                await tcp.ConnectAsync(IPAddress.Loopback, port, cts.Token);
                tcp.Close();
                await Task.Delay(30);
            }
            catch (SocketException)
            {
                return;
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        Assert.Fail($"端口 {port} 仍在监听。");
    }

    private static string Combined(Shared.Processes.ProcessResult result)
        => result.StandardOutput + "\n" + result.StandardError;

    private string CreateSubDir(string name)
    {
        var path = Path.Combine(_tempDir, name);
        Directory.CreateDirectory(path);
        return path;
    }
}
