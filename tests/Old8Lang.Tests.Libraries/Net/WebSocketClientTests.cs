using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using Old8Lang.NetLib;

namespace Old8Lang.Tests.Libraries.Net;

public class WebSocketClientTests
{
    private static async Task<WebSocket> AcceptWebSocketAsync(TcpClient peer, CancellationToken token)
    {
        var stream = peer.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        string? key = null;
        while (true)
        {
            var line = await reader.ReadLineAsync(token) ?? throw new IOException("Incomplete handshake");
            if (line.Length == 0) break;
            if (line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))
                key = line.Split(':', 2)[1].Trim();
        }

        if (key is null) throw new IOException("Missing WebSocket key");
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        var response = "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                       $"Sec-WebSocket-Accept: {accept}\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response), token);
        return WebSocket.CreateFromStream(stream, true, null, Timeout.InfiniteTimeSpan);
    }

    // 对端保持打开直到接收任务结束，避免把服务端提前释放产生的网络错误当作回调错误。
    private static async Task<Exception?> RunWithPeerAsync(
        Action<WebSocketClient> configure, Func<WebSocket, CancellationToken, Task> exchange)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        var client = new WebSocketClient($"ws://127.0.0.1:{port}/");
        configure(client);
        var connecting = client.ConnectAsync();
        try
        {
            using var peer = await listener.AcceptTcpClientAsync(token);
            using var socket = await AcceptWebSocketAsync(peer, token);
            await connecting.WaitAsync(token);
            Assert.True(client.IsConnected);
            await exchange(socket, token);
            return await Record.ExceptionAsync(() => client.DisposeAsync().AsTask().WaitAsync(token));
        }
        catch
        {
            await client.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            throw;
        }
    }

    [Theory]
    [InlineData(WebSocketMessageType.Text)]
    [InlineData(WebSocketMessageType.Binary)]
    public async Task CallbackCancellation_NotifiesErrorThenDisconnect(WebSocketMessageType type)
    {
        var events = new List<string>();
        var failure = new OperationCanceledException("callback");
        Exception? observed = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposalError = await RunWithPeerAsync(client =>
        {
            client.SetConnectedHandler(_ => events.Add($"connected:{client.IsConnected}"));
            client.SetTextMessageReceivedHandler(text => OnMessage("text", text));
            client.SetBinaryMessageReceivedHandler(bytes => OnMessage("binary", Encoding.UTF8.GetString(bytes)));
            client.SetErrorHandler(error =>
            {
                observed = error;
                events.Add($"error:{client.IsConnected}");
            });
            client.SetDisconnectedHandler(reason => events.Add($"disconnect:{client.IsConnected}:{reason}"));

            void OnMessage(string kind, string payload)
            {
                events.Add($"{kind}:{payload}:{client.IsConnected}");
                if (payload != "fail") return;
                entered.TrySetResult();
                throw failure;
            }
        }, async (socket, token) =>
        {
            await socket.SendAsync("first"u8.ToArray().AsMemory(), type, true, token);
            await socket.SendAsync("fail"u8.ToArray().AsMemory(), type, true, token);
            // 即使旧实现漏掉两种通知，也能通过释放等待接收任务完成并断言实际事件。
            await entered.Task.WaitAsync(token);
        });

        var kind = type == WebSocketMessageType.Text ? "text" : "binary";
        Assert.Null(disposalError);
        Assert.Same(failure, observed);
        Assert.Equal(["connected:True", $"{kind}:first:True", $"{kind}:fail:True", "error:False",
            "disconnect:False:WebSocket error: message handler failed"], events);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnhandledCallbackFailure_SurvivesReentrantCancellation(bool canceled)
    {
        Exception failure = canceled ? new OperationCanceledException("callback") : new InvalidOperationException("callback");
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reasons = new List<string>();
        var disposalError = await RunWithPeerAsync(client =>
        {
            client.SetDisconnectedHandler(reasons.Add);
            client.SetMessageReceivedHandler(_ =>
            {
                // 确定取消已经开始，再从同一个回调抛错。
                entered.TrySetResult(client.DisposeAsync().AsTask().IsCompletedSuccessfully);
                throw failure;
            });
        }, async (socket, token) =>
        {
            await socket.SendAsync("fail"u8.ToArray().AsMemory(), WebSocketMessageType.Text, true, token);
            Assert.True(await entered.Task.WaitAsync(token));
        });

        Assert.Same(failure, disposalError);
        Assert.Equal("WebSocket error: message handler failed", Assert.Single(reasons));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThrowingErrorHandler_StillDisconnectsOnceAndReportsFailure(bool canceled)
    {
        var original = new InvalidOperationException("callback");
        Exception handlerFailure = canceled ? new OperationCanceledException("error handler") : new IOException("error handler");
        var events = new List<string>();
        var entered = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposalError = await RunWithPeerAsync(client =>
        {
            client.SetTextMessageReceivedHandler(_ => throw original);
            client.SetErrorHandler(error =>
            {
                events.Add($"error:{client.IsConnected}:{client.DisposeAsync().AsTask().IsCompletedSuccessfully}");
                entered.TrySetResult(error);
                throw handlerFailure;
            });
            client.SetDisconnectedHandler(_ =>
                events.Add($"disconnect:{client.IsConnected}:{client.DisposeAsync().AsTask().IsCompletedSuccessfully}"));
        }, async (socket, token) =>
        {
            await socket.SendAsync("fail"u8.ToArray().AsMemory(), WebSocketMessageType.Text, true, token);
            Assert.Same(original, await entered.Task.WaitAsync(token));
        });

        Assert.Equal(["error:False:True", "disconnect:False:True"], events);
        Assert.Same(handlerFailure, disposalError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisconnectDuringMessage_NotifiesOnceAfterCallback(bool fail)
    {
        var entered = new TaskCompletionSource<WebSocketClient>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var events = new List<string>();
        var disposalError = await RunWithPeerAsync(client =>
        {
            client.SetErrorHandler(error => events.Add($"error:{error.Message}:{client.IsConnected}"));
            client.SetDisconnectedHandler(reason => events.Add($"disconnect:{reason}"));
            client.SetTextMessageReceivedHandler(_ =>
            {
                entered.TrySetResult(client);
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("disconnect");
                if (fail) throw new OperationCanceledException("callback");
            });
        }, (socket, token) => Task.Run(async () =>
        {
            // 同步消息回调暂不返回，独立完成本地主动断开和对端握手。
            try
            {
                await socket.SendAsync("start"u8.ToArray().AsMemory(), WebSocketMessageType.Text, true, token);
                var client = await entered.Task.WaitAsync(token);
                var disconnect = client.DisconnectAsync();
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", token);
                await disconnect.WaitAsync(token);
            }
            finally
            {
                release.Set();
            }
        }));

        Assert.Null(disposalError);
        if (fail)
            Assert.Equal(["error:callback:False", "disconnect:WebSocket error: message handler failed"], events);
        else
            Assert.Equal("disconnect:Disconnected from WebSocket server", Assert.Single(events));
    }

    [Fact]
    public async Task UnhandledMessageAndDisconnectFailures_PreservesBothExceptions()
    {
        var original = new OperationCanceledException("callback");
        var secondary = new IOException("disconnect");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposalError = await RunWithPeerAsync(client =>
        {
            client.SetBinaryMessageReceivedHandler(_ =>
            {
                entered.TrySetResult();
                throw original;
            });
            client.SetDisconnectedHandler(_ => throw secondary);
        }, async (socket, token) =>
        {
            await socket.SendAsync("fail"u8.ToArray().AsMemory(), WebSocketMessageType.Binary, true, token);
            await entered.Task.WaitAsync(token);
        });

        var failures = Assert.IsType<AggregateException>(disposalError);
        Assert.Collection(failures.InnerExceptions, ex => Assert.Same(original, ex), ex => Assert.Same(secondary, ex));
    }

    [Fact]
    public async Task RemoteClose_ThrowingDisconnectIsNotDispatchedAgain()
    {
        var failure = new InvalidOperationException("disconnect");
        var errors = new List<Exception>();
        var reasons = new List<string>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposalError = await RunWithPeerAsync(client =>
        {
            client.SetErrorHandler(errors.Add);
            client.SetDisconnectedHandler(reason =>
            {
                reasons.Add(reason);
                entered.TrySetResult();
                throw failure;
            });
        }, async (socket, token) =>
        {
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", token);
            await entered.Task.WaitAsync(token);
        });

        Assert.Equal("WebSocket connection closed", Assert.Single(reasons));
        Assert.Empty(errors);
        Assert.Same(failure, disposalError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposeAsync_StopsReceiveAndAllowsReentrantCallback(bool disposeInCallback)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serverRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = Task.Run(async () =>
        {
            // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
            using var peer = await listener.AcceptTcpClientAsync();
            using var handshakeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var socket = await AcceptWebSocketAsync(peer, handshakeTimeout.Token);
            if (disposeInCallback)
                await socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes("dispose")), WebSocketMessageType.Text, true, CancellationToken.None);
            await serverRelease.Task.WaitAsync(TimeSpan.FromSeconds(5));
        });
        var client = new WebSocketClient($"ws://127.0.0.1:{port}/");
        var callbackDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new List<Exception>();
        client.SetErrorHandler(errors.Add);
        client.SetTextMessageReceivedHandler(_ =>
        {
            var disposal = client.DisposeAsync();
            if (disposal.IsCompletedSuccessfully) callbackDone.TrySetResult();
            else callbackDone.TrySetException(new InvalidOperationException("回调内释放不可等待自身"));
        });
        try
        {
            await client.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(5));
            if (disposeInCallback) await callbackDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var first = client.DisposeAsync().AsTask();
            var second = client.DisposeAsync().AsTask();
            await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(client.IsConnected);
            Assert.Empty(errors);
            await client.DisposeAsync();
        }
        finally
        {
            serverRelease.TrySetResult();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static readonly string[] expectedTexts = [ "", "part", "barrier" ];

    [Fact]
    public async Task ReceiveLoop_DispatchesEmptyMessagesAndEmptyFinalFragment()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
            using var peer = await listener.AcceptTcpClientAsync();
            using var handshakeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var socket = await AcceptWebSocketAsync(peer, handshakeTimeout.Token);
            await socket.SendAsync(new ArraySegment<byte>([]), WebSocketMessageType.Text, true, CancellationToken.None);
            await socket.SendAsync(new ArraySegment<byte>([]), WebSocketMessageType.Binary, true, CancellationToken.None);
            await socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes("part")), WebSocketMessageType.Text, false, CancellationToken.None);
            await socket.SendAsync(new ArraySegment<byte>([]), WebSocketMessageType.Text, true, CancellationToken.None);
            await socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes("barrier")), WebSocketMessageType.Text, true, CancellationToken.None);
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
        });
        var texts = new List<string>();
        var binaries = new List<byte[]>();
        var errors = new List<Exception>();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var client = new WebSocketClient($"ws://127.0.0.1:{port}/");
        client.SetErrorHandler(errors.Add);
        client.SetTextMessageReceivedHandler(texts.Add);
        client.SetBinaryMessageReceivedHandler(binaries.Add);
        client.SetDisconnectedHandler(_ => closed.TrySetResult());
        await client.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await server.WaitAsync(TimeSpan.FromSeconds(5));
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(expectedTexts, texts);
        Assert.Single(binaries);
        Assert.Empty(binaries[0]);
        Assert.Empty(errors);
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task HandlerFailure_StopsConnectionAndIsNotSwallowed()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = ServeAsync(timeout.Token);

        async Task ServeAsync(CancellationToken token)
        {
            using var first = await listener.AcceptTcpClientAsync(token);
            using var firstSocket = await AcceptWebSocketAsync(first, token);
            using var second = await listener.AcceptTcpClientAsync(token);
            using var secondSocket = await AcceptWebSocketAsync(second, token);
            await secondSocket.SendAsync("x"u8.ToArray().AsMemory(), WebSocketMessageType.Text, true, token);
            await release.Task.WaitAsync(token);
        }

        try
        {
            var rejected = new WebSocketClient($"ws://127.0.0.1:{port}/");
            rejected.SetConnectedHandler(_ => throw new TimeZoneNotFoundException("connected"));
            var connect = await Assert.ThrowsAsync<TimeZoneNotFoundException>(() => rejected.ConnectAsync().WaitAsync(timeout.Token));
            Assert.Equal("connected", connect.Message);
            Assert.False(rejected.IsConnected);
            await rejected.DisposeAsync();

            var client = new WebSocketClient($"ws://127.0.0.1:{port}/");
            var disconnected = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            client.SetDisconnectedHandler(message => disconnected.TrySetResult(message));
            client.SetTextMessageReceivedHandler(_ => throw new TimeZoneNotFoundException("secret"));
            await client.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("WebSocket error: message handler failed", await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(client.IsConnected);
            // 没有错误处理函数时，释放会报告处理函数的原始错误。
            var failure = await Assert.ThrowsAsync<TimeZoneNotFoundException>(() => client.DisposeAsync().AsTask().WaitAsync(timeout.Token));
            Assert.Equal("secret", failure.Message);
        }
        finally
        {
            release.TrySetResult();
            listener.Stop();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
