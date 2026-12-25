using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using Old8Lang.NetLib;

namespace Old8Lang.Tests.Libraries.Net;

public class WebSocketClientTests
{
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
            var stream = peer.GetStream();
            var request = new List<byte>();
            var buffer = new byte[1];
            while (!Encoding.ASCII.GetString([.. request]).EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                if (await stream.ReadAsync(buffer) == 0) throw new IOException("Incomplete handshake");
                request.Add(buffer[0]);
            }
            var key = Encoding.ASCII.GetString([.. request]).Split("\r\n")
                .Single(line => line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase)).Split(':', 2)[1].Trim();
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"));
            using var socket = WebSocket.CreateFromStream(stream, true, null, Timeout.InfiniteTimeSpan);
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
            var stream = peer.GetStream();
            var request = new List<byte>();
            var buffer = new byte[1];
            while (!Encoding.ASCII.GetString([.. request]).EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                if (await stream.ReadAsync(buffer) == 0) throw new IOException("Incomplete handshake");
                request.Add(buffer[0]);
            }
            var key = Encoding.ASCII.GetString([.. request]).Split("\r\n")
                .Single(line => line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase)).Split(':', 2)[1].Trim();
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"));
            using var socket = WebSocket.CreateFromStream(stream, true, null, Timeout.InfiniteTimeSpan);
            await socket.SendAsync(new ArraySegment<byte>([]), WebSocketMessageType.Text, true, CancellationToken.None);
            await socket.SendAsync(new ArraySegment<byte>([]), WebSocketMessageType.Binary, true, CancellationToken.None);
            await socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes("part")), WebSocketMessageType.Text, false, CancellationToken.None);
            await socket.SendAsync(new ArraySegment<byte>([]), WebSocketMessageType.Text, true, CancellationToken.None);
            await socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes("barrier")), WebSocketMessageType.Text, true, CancellationToken.None);
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
        });
        var texts = new List<string>();
        var binaries = new List<byte[]>();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var client = new WebSocketClient($"ws://127.0.0.1:{port}/");
        client.SetTextMessageReceivedHandler(texts.Add);
        client.SetBinaryMessageReceivedHandler(binaries.Add);
        client.SetDisconnectedHandler(_ => closed.TrySetResult());
        await client.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await server.WaitAsync(TimeSpan.FromSeconds(5));
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new[] { "", "part", "barrier" }, texts);
        Assert.Single(binaries);
        Assert.Empty(binaries[0]);
    }

    [Fact]
    public async Task HandlerFailure_StopsConnectionAndIsNotSwallowed()
    {
        using var listener = new HttpListener();
        var port = WebApiHttpServer.FindAvailableLoopbackPort();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = Task.Run(async () =>
        {
            for (var index = 0; index < 2; index++)
            {
                // ReSharper disable once AccessToDisposedClosure // 方法结束前会等待该任务
                var context = await listener.GetContextAsync();
                var socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
                if (index == 1)
                    await socket.SendAsync(Encoding.UTF8.GetBytes("x"), WebSocketMessageType.Text, true, CancellationToken.None);
            }

            await release.Task;
        });
        try
        {
            var rejected = new WebSocketClient($"ws://127.0.0.1:{port}/");
            rejected.SetConnectedHandler(_ => throw new TimeZoneNotFoundException("connected"));
            var connect = await Assert.ThrowsAsync<TimeZoneNotFoundException>(() => rejected.ConnectAsync());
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
            var failure = await Assert.ThrowsAsync<TimeZoneNotFoundException>(async () => await client.DisposeAsync());
            Assert.Equal("secret", failure.Message);
        }
        finally
        {
            release.TrySetResult();
            listener.Close();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
