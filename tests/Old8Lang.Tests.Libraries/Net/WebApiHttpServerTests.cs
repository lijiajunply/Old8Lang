using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Old8Lang.NetLib;

namespace Old8Lang.Tests.Libraries.Net;

/// <summary>
/// WebApiHttpServer CLR 传输层与队列/停机/错误隔离测试
/// </summary>
public class WebApiHttpServerTests
{
    [Fact]
    public async Task RegisterRoute_RejectsDuplicatesAndFreezesAfterStart()
    {
        using var server = new WebApiHttpServer();
        server.RegisterRoute("GET", "/health", _ => WebApiResponseSnapshot.Json("""{"status":"ok"}"""));

        Assert.Throws<InvalidOperationException>(() =>
            server.RegisterRoute("GET", "/health", _ => WebApiResponseSnapshot.PlainText("dup")));

        var port = WebApiHttpServer.FindAvailableLoopbackPort();
        var started = new ManualResetEventSlim(false);
        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
        var runTask = Task.Run(() => server.Run("127.0.0.1", port, onStarted: () => started.Set()));

        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            Assert.Throws<InvalidOperationException>(() =>
                server.RegisterRoute("GET", "/late", _ => WebApiResponseSnapshot.PlainText("late")));
        }
        finally
        {
            server.Stop();
            await runTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task HttpServer_Handles404_405_413_500Recovery_AndRestartOnSamePort()
    {
        var port = WebApiHttpServer.FindAvailableLoopbackPort();
        using var server = new WebApiHttpServer(maxQueueSize: 8, maxRequestBodyBytes: 1024);
        server.RegisterRoute("GET", "/ok", _ => WebApiResponseSnapshot.PlainText("ok"));
        server.RegisterRoute("POST", "/echo", req => WebApiResponseSnapshot.PlainText(req.BodyText));
        server.RegisterRoute("GET", "/boom", _ => throw new InvalidOperationException("boom"));

        var started = new ManualResetEventSlim(false);
        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
        var runTask = Task.Run(() => server.Run("127.0.0.1", port, onStarted: () => started.Set()));

        using var http = new HttpClient();
        http.BaseAddress = new Uri($"http://127.0.0.1:{port}");
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));

            // 404
            var notFound = await http.GetAsync("/no-such-path");
            Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);

            // 405 + Allow
            var wrongMethod = await http.PostAsync("/ok", new StringContent(""));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, wrongMethod.StatusCode);
            Assert.Contains("GET", wrongMethod.Content.Headers.Allow);

            // 413 (chunked without Content-Length)
            var oversizedContent = new StreamContent(new MemoryStream(new byte[2048]));
            oversizedContent.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var chunkedReq = new HttpRequestMessage(HttpMethod.Post, "/echo");
            chunkedReq.Content = oversizedContent;
            chunkedReq.Headers.TransferEncodingChunked = true;
            var tooLarge = await http.SendAsync(chunkedReq);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);

            // 500 隔离且下一次请求仍成功
            var boom = await http.GetAsync("/boom");
            Assert.Equal(HttpStatusCode.InternalServerError, boom.StatusCode);
            var boomBody = await boom.Content.ReadAsStringAsync();
            Assert.DoesNotContain("InvalidOperationException", boomBody);

            var afterBoom = await http.GetAsync("/ok");
            Assert.Equal(HttpStatusCode.OK, afterBoom.StatusCode);
            Assert.Equal("ok", await afterBoom.Content.ReadAsStringAsync());
        }
        finally
        {
            server.Stop();
            await runTask.WaitAsync(TimeSpan.FromSeconds(5));
        }

        // 停止后同一端口可重新绑定
        using var server2 = new WebApiHttpServer();
        server2.RegisterRoute("GET", "/ok", _ => WebApiResponseSnapshot.PlainText("restarted"));
        var started2 = new ManualResetEventSlim(false);
        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
        var runTask2 = Task.Run(() => server2.Run("127.0.0.1", port, onStarted: () => started2.Set()));
        try
        {
            Assert.True(started2.Wait(TimeSpan.FromSeconds(5)));
            var resp = await http.GetAsync("/ok");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Equal("restarted", await resp.Content.ReadAsStringAsync());
        }
        finally
        {
            server2.Stop();
            await runTask2.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task HttpServer_Returns503WhenQueueIsFull()
    {
        var port = WebApiHttpServer.FindAvailableLoopbackPort();
        var enterHandler = new ManualResetEventSlim(false);
        var releaseHandler = new ManualResetEventSlim(false);

        using var server = new WebApiHttpServer(maxQueueSize: 1);
        server.RegisterRoute("GET", "/slow", _ =>
        {
            enterHandler.Set();
            releaseHandler.Wait(TimeSpan.FromSeconds(5));
            return WebApiResponseSnapshot.PlainText("done");
        });

        var started = new ManualResetEventSlim(false);
        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
        var runTask = Task.Run(() => server.Run("127.0.0.1", port, onStarted: () => started.Set()));

        using var http = new HttpClient();
        http.BaseAddress = new Uri($"http://127.0.0.1:{port}");
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));

            // 第 1 个请求进入处理器阻塞
            var req1 = http.GetAsync("/slow");
            Assert.True(enterHandler.Wait(TimeSpan.FromSeconds(5)));

            // 并发发出多个请求，maxQueueSize=1 时必然触发至少一个 503；
            // 等待首个完成的响应即证明队列已满，不依赖固定等待。
            var burst = Enumerable.Range(0, 6).Select(_ => http.GetAsync("/slow")).ToArray();
            var firstCompleted = await Task.WhenAny(burst).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await firstCompleted).StatusCode);

            releaseHandler.Set();

            var allResponses = await Task.WhenAll([req1, .. burst]);
            Assert.Contains(allResponses, r => r.StatusCode == HttpStatusCode.ServiceUnavailable);
            Assert.Contains(allResponses, r => r.StatusCode == HttpStatusCode.OK);
        }
        finally
        {
            releaseHandler.Set();
            server.Stop();
            await runTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task RequestBodyLimit_ExactOneMiB_FixedAndChunkedSucceed_OverByOneByteRejectedWithoutHandler()
    {
        const int maxBytes = WebApiHttpServer.DefaultMaxRequestBodyBytes;
        var port = WebApiHttpServer.FindAvailableLoopbackPort();
        var handlerCalls = 0;
        using var server = new WebApiHttpServer();
        server.RegisterRoute("POST", "/size", req =>
        {
            // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
            Interlocked.Increment(ref handlerCalls);
            return WebApiResponseSnapshot.PlainText(req.BodyText.Length.ToString(CultureInfo.InvariantCulture));
        });

        var started = new ManualResetEventSlim(false);
        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
        var runTask = Task.Run(() => server.Run("127.0.0.1", port, onStarted: () => started.Set()));

        using var http = new HttpClient();
        http.BaseAddress = new Uri($"http://127.0.0.1:{port}");
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            var exact = BuildJsonOfExactBytes(maxBytes);
            var over = BuildJsonOfExactBytes(maxBytes + 1);

            foreach (var chunked in new[] { false, true })
            {
                var exactResponse = await SendPayloadAsync(http, "/size", exact, chunked);
                Assert.Equal(HttpStatusCode.OK, exactResponse.StatusCode);
                Assert.Equal(maxBytes.ToString(CultureInfo.InvariantCulture),
                    await exactResponse.Content.ReadAsStringAsync());

                var overResponse = await SendPayloadAsync(http, "/size", over, chunked);
                Assert.Equal(HttpStatusCode.RequestEntityTooLarge, overResponse.StatusCode);
            }

            Assert.Equal(2, Volatile.Read(ref handlerCalls));
        }
        finally
        {
            server.Stop();
            await runTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task Queue_ProcessesAcceptedRequestsSeriallyOnOwnerThread_AndRejectsExcessWith503()
    {
        var port = WebApiHttpServer.FindAvailableLoopbackPort();
        using var server = new WebApiHttpServer(maxQueueSize: 2);
        var firstEntered = new ManualResetEventSlim(false);
        var releaseFirst = new ManualResetEventSlim(false);
        var statsLock = new object();
        var active = 0;
        var maxActive = 0;
        var firstCalls = 0;
        var ownerThreadId = -1;
        var handlerThreads = new ConcurrentBag<int>();
        var executedIds = new ConcurrentQueue<string>();

        server.RegisterRoute("GET", "/gate", req =>
        {
            var id = req.Headers.TryGetValue("X-Id", out var value) ? value : "?";
            handlerThreads.Add(Environment.CurrentManagedThreadId);
            lock (statsLock)
            {
                active++;
                if (active > maxActive) maxActive = active;
            }

            executedIds.Enqueue(id);
            try
            {
                if (Interlocked.Increment(ref firstCalls) == 1)
                {
                    firstEntered.Set();
                    if (!releaseFirst.Wait(TimeSpan.FromSeconds(10)))
                    {
                        throw new TimeoutException("首个处理器未被释放。");
                    }
                }

                return WebApiResponseSnapshot.PlainText(id);
            }
            finally
            {
                lock (statsLock)
                {
                    active--;
                }
            }
        });

        var started = new ManualResetEventSlim(false);
        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
        var runTask = Task.Run(() => server.Run("127.0.0.1", port, onStarted: () =>
        {
            ownerThreadId = Environment.CurrentManagedThreadId;
            started.Set();
        }));

        using var http = new HttpClient();
        http.BaseAddress = new Uri($"http://127.0.0.1:{port}");
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            var firstRequest = SendGetWithIdAsync(http, "/gate", "0");
            Assert.True(firstEntered.Wait(TimeSpan.FromSeconds(5)));

            var burst = Enumerable.Range(1, 8)
                .Select(i => SendGetWithIdAsync(http, "/gate", i.ToString(CultureInfo.InvariantCulture)))
                .ToArray();

            // 首个处理器仍阻塞时，只有队列已满导致的 503 能先完成。
            var firstCompleted = await Task.WhenAny(burst).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await firstCompleted).StatusCode);

            releaseFirst.Set();

            var firstResponse = await firstRequest.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
            Assert.Equal("0", await firstResponse.Content.ReadAsStringAsync());

            var burstResponses = await Task.WhenAll(burst).WaitAsync(TimeSpan.FromSeconds(10));
            var accepted = burstResponses.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
            var rejected = burstResponses.Where(r => r.StatusCode == HttpStatusCode.ServiceUnavailable).ToList();
            Assert.NotEmpty(accepted);
            Assert.NotEmpty(rejected);
            Assert.Equal(burstResponses.Length, accepted.Count + rejected.Count);
            Assert.All(accepted, r => Assert.False(string.IsNullOrEmpty(r.Content.ReadAsStringAsync().GetAwaiter().GetResult())));

            lock (statsLock)
            {
                Assert.Equal(1, maxActive);
            }

            Assert.All(handlerThreads, threadId => Assert.Equal(ownerThreadId, threadId));
            var executed = executedIds.ToArray();
            Assert.Equal(1 + accepted.Count, executed.Length);
            Assert.Equal(executed.Length, executed.Distinct(StringComparer.Ordinal).Count());
        }
        finally
        {
            releaseFirst.Set();
            server.Stop();
            await runTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task StopInsideCallback_DrainsQueuedRequestsWith503_AndRepeatedStopIsSafe()
    {
        var port = WebApiHttpServer.FindAvailableLoopbackPort();
        using var server = new WebApiHttpServer(maxQueueSize: 2);
        var stopEntered = new ManualResetEventSlim(false);
        var allowStop = new ManualResetEventSlim(false);
        var queuedExecuted = 0;

        server.RegisterRoute("GET", "/stop", _ =>
        {
            stopEntered.Set();
            Assert.True(allowStop.Wait(TimeSpan.FromSeconds(10)));
            // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
            server.Stop();
            // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
            server.Stop();
            return WebApiResponseSnapshot.PlainText("stopped");
        });
        server.RegisterRoute("GET", "/queued", _ =>
        {
            // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
            Interlocked.Increment(ref queuedExecuted);
            return WebApiResponseSnapshot.PlainText("queued");
        });

        var started = new ManualResetEventSlim(false);
        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
        var runTask = Task.Run(() => server.Run("127.0.0.1", port, onStarted: () => started.Set()));

        using var http = new HttpClient();
        http.BaseAddress = new Uri($"http://127.0.0.1:{port}");
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            var stopRequest = http.GetAsync("/stop");
            Assert.True(stopEntered.Wait(TimeSpan.FromSeconds(5)));

            var burst = Enumerable.Range(0, 8).Select(_ => http.GetAsync("/queued")).ToArray();
            var firstCompleted = await Task.WhenAny(burst).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await firstCompleted).StatusCode);

            allowStop.Set();

            var stopResponse = await stopRequest.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.OK, stopResponse.StatusCode);
            var allResponses = await Task.WhenAll(burst).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.All(allResponses, r =>
                Assert.True(r.StatusCode is HttpStatusCode.OK or HttpStatusCode.ServiceUnavailable));
            Assert.Contains(allResponses, r => r.StatusCode == HttpStatusCode.ServiceUnavailable);
            Assert.Equal(0, Volatile.Read(ref queuedExecuted));

            await runTask.WaitAsync(TimeSpan.FromSeconds(5));
            server.Stop();
            server.Stop();
        }
        finally
        {
            allowStop.Set();
            server.Stop();
        }
    }

    [Fact]
    public async Task ExternalStop_DrainsQueuedRequestsWith503_RepeatedStop_Dispose_AndPortRebind()
    {
        var port = WebApiHttpServer.FindAvailableLoopbackPort();
        using var server = new WebApiHttpServer(maxQueueSize: 2);
        var handlerEntered = new ManualResetEventSlim(false);
        var releaseHandler = new ManualResetEventSlim(false);
        var queuedExecuted = 0;

        server.RegisterRoute("GET", "/slow", _ =>
        {
            handlerEntered.Set();
            Assert.True(releaseHandler.Wait(TimeSpan.FromSeconds(10)));
            return WebApiResponseSnapshot.PlainText("slow");
        });
        server.RegisterRoute("GET", "/queued", _ =>
        {
            // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
            Interlocked.Increment(ref queuedExecuted);
            return WebApiResponseSnapshot.PlainText("queued");
        });

        var started = new ManualResetEventSlim(false);
        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
        var runTask = Task.Run(() => server.Run("127.0.0.1", port, onStarted: () => started.Set()));

        using var http = new HttpClient();
        http.BaseAddress = new Uri($"http://127.0.0.1:{port}");
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            var slowRequest = http.GetAsync("/slow");
            Assert.True(handlerEntered.Wait(TimeSpan.FromSeconds(5)));

            var burst = Enumerable.Range(0, 8).Select(_ => http.GetAsync("/queued")).ToArray();
            var firstCompleted = await Task.WhenAny(burst).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await firstCompleted).StatusCode);

            server.Stop();
            server.Stop();
            releaseHandler.Set();

            var slowResponse = await slowRequest.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.OK, slowResponse.StatusCode);
            Assert.Equal("slow", await slowResponse.Content.ReadAsStringAsync());

            var allResponses = await Task.WhenAll(burst).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.All(allResponses, r =>
            {
                var body = r.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                Assert.True(
                    r.StatusCode == HttpStatusCode.ServiceUnavailable,
                    $"预期 503，实际 {r.StatusCode}，Content-Type='{r.Content.Headers.ContentType}'，Body='{body}'，queuedExecuted={Volatile.Read(ref queuedExecuted)}");
            });
            Assert.Equal(0, Volatile.Read(ref queuedExecuted));

            await runTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            releaseHandler.Set();
            server.Stop();
        }

        // 重复 Dispose 不抛异常，释放后无法再次运行。
        // ReSharper disable once DisposeOnUsingVariable // 由 using 统一释放，闭包仅在释放前使用该对象
        server.Dispose();
        // ReSharper disable once DisposeOnUsingVariable // 由 using 统一释放，闭包仅在释放前使用该对象
        server.Dispose();
        Assert.Throws<ObjectDisposedException>(() => server.Run("127.0.0.1", port));

        // 停止后同一端口可由新实例重新绑定。
        using var restarted = new WebApiHttpServer();
        restarted.RegisterRoute("GET", "/ok", _ => WebApiResponseSnapshot.PlainText("rebound"));
        var startedAgain = new ManualResetEventSlim(false);
        // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
        var runAgain = Task.Run(() => restarted.Run("127.0.0.1", port, onStarted: () => startedAgain.Set()));
        try
        {
            Assert.True(startedAgain.Wait(TimeSpan.FromSeconds(5)));
            var response = await http.GetAsync("/ok");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("rebound", await response.Content.ReadAsStringAsync());
        }
        finally
        {
            restarted.Stop();
            await runAgain.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task<HttpResponseMessage> SendPayloadAsync(
        HttpClient http,
        string path,
        string payload,
        bool chunked)
    {
        var bytes = Encoding.UTF8.GetBytes(payload);
        HttpContent content;
        if (chunked)
        {
            content = new StreamContent(new MemoryStream(bytes));
        }
        else
        {
            content = new ByteArrayContent(bytes);
        }

        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Content = content;
        if (chunked)
        {
            request.Headers.TransferEncodingChunked = true;
        }

        return await http.SendAsync(request);
    }

    private static string BuildJsonOfExactBytes(int totalBytes)
    {
        const string prefix = "{\"pad\":\"";
        const string suffix = "\"}";
        var padding = totalBytes - prefix.Length - suffix.Length;
        return prefix + new string('a', padding) + suffix;
    }

    private static async Task<HttpResponseMessage> SendGetWithIdAsync(HttpClient http, string path, string id)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Id", id);
        return await http.SendAsync(request);
    }
}
