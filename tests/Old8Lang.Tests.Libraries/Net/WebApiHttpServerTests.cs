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
        var runTask = Task.Run(() => server.Run("127.0.0.1", port, onStarted: () => started.Set()));

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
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
            using var chunkedReq = new HttpRequestMessage(HttpMethod.Post, "/echo") { Content = oversizedContent };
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
        var runTask = Task.Run(() => server.Run("127.0.0.1", port, onStarted: () => started.Set()));

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));

            // 第 1 个请求进入处理器阻塞
            var req1 = http.GetAsync("/slow");
            Assert.True(enterHandler.Wait(TimeSpan.FromSeconds(5)));

            // 并发发出多个请求，maxQueueSize=1 时必然触发至少一个 503
            var burst = Enumerable.Range(0, 6).Select(_ => http.GetAsync("/slow")).ToArray();
            await Task.Delay(200);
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
}
