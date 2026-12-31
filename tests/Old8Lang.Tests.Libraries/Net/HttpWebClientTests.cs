using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Old8Lang.Tests.Libraries.Net;

[Trait("Category", "PerformanceSmoke")]
public class HttpWebClientTests
{
    private sealed record RecordedRequest(string Method, string Target, Dictionary<string, string> Headers, string Body);

    private sealed record ResponseSpec(int StatusCode, string Body, int DelayMs = 0);

    /// <summary>
    /// 动态端口的回环 HTTP 服务：记录方法、目标、请求头与请求体，响应按用例释放。
    /// </summary>
    private sealed class LoopbackHttpServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly Func<RecordedRequest, ResponseSpec> _handler;
        private readonly List<RecordedRequest> _requests = [];
        private readonly Task _loop;
        private readonly Lock _gate = new();
        private readonly TaskCompletionSource _requestReceived =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public LoopbackHttpServer(Func<RecordedRequest, ResponseSpec> handler)
        {
            _handler = handler;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            _loop = Task.Run(AcceptLoopAsync);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public string Url(string path) => $"http://127.0.0.1:{Port}{path}";

        public IReadOnlyList<RecordedRequest> Requests
        {
            get
            {
                lock (_gate)
                {
                    return [.. _requests];
                }
            }
        }

        /// <summary>首个请求完整读入并记录后完成。</summary>
        public Task RequestReceived => _requestReceived.Task;

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_cts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException)
                {
                    return;
                }

                _ = Task.Run(() => HandleClientAsync(client));
            }
        }

        private async Task HandleClientAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    await using var stream = client.GetStream();
                    var request = await ReadRequestAsync(stream, _cts.Token);
                    if (request is null)
                    {
                        return;
                    }

                    lock (_gate)
                    {
                        _requests.Add(request);
                    }

                    _requestReceived.TrySetResult();

                    var response = _handler(request);
                    if (response.DelayMs > 0)
                    {
                        await Task.Delay(response.DelayMs, _cts.Token);
                    }

                    var bodyBytes = Encoding.UTF8.GetBytes(response.Body);
                    var statusText = response.StatusCode switch
                    {
                        200 => "OK",
                        201 => "Created",
                        _ => "Status"
                    };
                    var header = $"HTTP/1.1 {response.StatusCode} {statusText}\r\n" +
                                 "Content-Type: application/json\r\n" +
                                 $"Content-Length: {bodyBytes.Length}\r\n" +
                                 "Connection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(header), _cts.Token);
                    await stream.WriteAsync(bodyBytes, _cts.Token);
                    await stream.FlushAsync(_cts.Token);
                }
                catch (OperationCanceledException caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
                catch (IOException caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
            }
        }

        private static async Task<RecordedRequest?> ReadRequestAsync(NetworkStream stream, CancellationToken token)
        {
            var headerBytes = new List<byte>(256);
            var single = new byte[1];
            while (true)
            {
                var read = await stream.ReadAsync(single.AsMemory(0, 1), token);
                if (read == 0)
                {
                    return null;
                }

                headerBytes.Add(single[0]);
                if (headerBytes.Count >= 4 &&
                    headerBytes[^4] == (byte)'\r' && headerBytes[^3] == (byte)'\n' &&
                    headerBytes[^2] == (byte)'\r' && headerBytes[^1] == (byte)'\n')
                {
                    break;
                }
            }

            var headerText = Encoding.ASCII.GetString([.. headerBytes]);
            var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0)
            {
                return null;
            }

            var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (requestLine.Length < 2)
            {
                return null;
            }

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 1; i < lines.Length; i++)
            {
                var separator = lines[i].IndexOf(':');
                if (separator <= 0)
                {
                    continue;
                }

                var name = lines[i][..separator].Trim();
                var value = lines[i][(separator + 1)..].Trim();
                headers[name] = value;
            }

            var contentLength = 0;
            if (headers.TryGetValue("Content-Length", out var lengthText))
            {
                contentLength = int.TryParse(lengthText, out var parsedLength) ? parsedLength : 0;
            }

            var bodyBytes = new byte[contentLength];
            var offset = 0;
            while (offset < contentLength)
            {
                var read = await stream.ReadAsync(bodyBytes.AsMemory(offset, contentLength - offset), token);
                if (read == 0)
                {
                    break;
                }

                offset += read;
            }

            return new RecordedRequest(
                requestLine[0],
                requestLine[1],
                headers,
                Encoding.UTF8.GetString(bodyBytes, 0, offset));
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener.Stop();
            try
            {
                await _loop;
            }
            catch (OperationCanceledException caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
            catch (ObjectDisposedException caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
            _cts.Dispose();
        }
    }

    [Fact]
    public async Task HttpClient_ShouldBeAbleToSendGetRequest()
    {
        await using var server = new LoopbackHttpServer(_ => new ResponseSpec(200, "{\"id\":1,\"title\":\"loopback\"}"));
        using var client = new NetLib.HttpWebClient();
        client.SetTimeout(5000);

        var response = await client.GetAsync(server.Url("/posts/1"));

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(200, response.StatusCode);
        Assert.Contains("loopback", response.Content);
        Assert.NotNull(response.Headers);
        Assert.NotEmpty(response.Headers);
        var request = Assert.Single(server.Requests);
        Assert.Equal("GET", request.Method);
        Assert.Equal("/posts/1", request.Target);
    }

    [Fact]
    public async Task HttpClient_ShouldBeAbleToSendPostRequest()
    {
        await using var server = new LoopbackHttpServer(request =>
            new ResponseSpec(201, $"{{\"echoMethod\":\"{request.Method}\",\"echo\":{request.Body}}}"));
        using var client = new NetLib.HttpWebClient();
        client.SetTimeout(5000);

        var content = "{\"title\":\"test\",\"body\":\"test body\",\"userId\":1}";
        var response = await client.PostAsync(server.Url("/posts"), content);

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(201, response.StatusCode);
        Assert.Contains("\"echoMethod\":\"POST\"", response.Content);
        Assert.Contains("\"title\":\"test\"", response.Content);
        var request = Assert.Single(server.Requests);
        Assert.Equal("POST", request.Method);
        Assert.Equal("/posts", request.Target);
        Assert.Equal(content, request.Body);
        Assert.True(request.Headers.TryGetValue("Content-Type", out var contentType));
        Assert.Contains("application/json", contentType);
    }

    [Fact]
    public async Task HttpClient_ShouldHandleDefaultHeaders()
    {
        await using var server = new LoopbackHttpServer(_ => new ResponseSpec(200, "{\"ok\":true}"));
        using var client = new NetLib.HttpWebClient();

        client.AddDefaultHeader("User-Agent", "Old8Lang/1.0");
        client.AddDefaultHeader("Accept", "application/json");
        client.SetTimeout(5000);

        var response = await client.GetAsync(server.Url("/posts/1"));
        Assert.True(response.IsSuccessStatusCode);

        client.RemoveDefaultHeader("User-Agent");
        response = await client.GetAsync(server.Url("/posts/1"));
        Assert.True(response.IsSuccessStatusCode);

        var requests = server.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal("GET", requests[0].Method);
        Assert.Equal("Old8Lang/1.0", requests[0].Headers["User-Agent"]);
        Assert.Equal("application/json", requests[0].Headers["Accept"]);
        Assert.False(requests[1].Headers.TryGetValue("User-Agent", out var userAgent) &&
                     userAgent == "Old8Lang/1.0");
        Assert.Equal("application/json", requests[1].Headers["Accept"]);
    }

    [Fact]
    public async Task HttpClient_ShouldHandleInvalidUrl()
    {
        using var client = new NetLib.HttpWebClient();
        client.SetTimeout(1000);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await client.GetAsync("invalid-url");
        });
    }

    [Fact]
    public async Task HttpClient_ShouldHandleTimeout()
    {
        // 机器繁忙时，客户端可能在发出请求前就已超时，服务端永远收不到请求。
        // 这样的一轮没有测到“服务端迟迟不响应”，因此放宽时限再测；每一轮都必须以客户端超时结束。
        // 服务端最终会正常应答：SetTimeout 失效时请求会成功，断言随之失败，不会等到 HttpClient 默认的 100 秒超时。
        foreach (var timeoutMs in (int[])[500, 2000, 8000])
        {
            await using var server = new LoopbackHttpServer(_ =>
                new ResponseSpec(200, "{\"late\":true}", DelayMs: timeoutMs * 4));
            using var client = new NetLib.HttpWebClient();
            client.SetTimeout(timeoutMs);

            var pending = client.GetAsync(server.Url("/delay/1"));
            var receivedWhilePending = await Task.WhenAny(server.RequestReceived, pending) != pending;

            var exception = await Assert.ThrowsAsync<TaskCanceledException>(() => pending);
            Assert.IsType<TimeoutException>(exception.InnerException);
            if (!receivedWhilePending)
            {
                continue;
            }

            var request = Assert.Single(server.Requests);
            Assert.Equal("GET", request.Method);
            Assert.Equal("/delay/1", request.Target);
            return;
        }

        Assert.Fail("三轮时限内服务端都没有在客户端超时前收到请求。");
    }
}
