using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Old8Lang.GuiLib.Web;

namespace Old8Lang.GuiLib.Web.Local;

/// <summary>
/// 单个浏览器 WebSocket 连接：出站经单写者 Channel 串行发送，入站做 1 MB 单帧/整消息硬上限与严格解析。
/// </summary>
internal sealed class WebSocketClientConnection
{
    private readonly WebSocket _socket;
    private readonly TcpClient _client;
    private readonly Action<WebSocketClientConnection, byte[]> _onMessage;
    private readonly Action<WebSocketClientConnection> _onClosed;
    private readonly Channel<string> _outbound = Channel.CreateUnbounded<string>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly CancellationTokenSource _cts = new();

    private int _state; // 0 = open, 1 = closing, 2 = disposed
    private int _started;
    private int _cleanupDone;
    private int _closeCode = 1000;
    private string _closeReason = string.Empty;

    public WebSocketClientConnection(
        WebSocket socket,
        TcpClient client,
        Action<WebSocketClientConnection, byte[]> onMessage,
        Action<WebSocketClientConnection> onClosed)
    {
        _socket = socket;
        _client = client;
        _onMessage = onMessage;
        _onClosed = onClosed;
    }

    /// <summary>入队一条已序列化的 JSON 文本帧。</summary>
    public void Enqueue(string json)
    {
        if (Volatile.Read(ref _state) != 0)
        {
            return;
        }

        _outbound.Writer.TryWrite(json);
    }

    /// <summary>启动读写循环（由 UI 线程在附加连接后调用一次）。</summary>
    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        if (Volatile.Read(ref _state) != 0)
        {
            Cleanup();
            return;
        }

        _ = Task.Run(WriteLoopAsync);
        _ = Task.Run(ReadLoopAsync);
    }

    /// <summary>请求以指定关闭码结束连接；已入队的帧会先发送完毕。</summary>
    public void Close(int code, string reason)
    {
        if (Interlocked.CompareExchange(ref _state, 1, 0) != 0)
        {
            return;
        }

        _closeCode = code;
        _closeReason = reason;
        _outbound.Writer.TryComplete();
        if (Volatile.Read(ref _started) == 0)
        {
            Cleanup();
        }
    }

    private async Task WriteLoopAsync()
    {
        try
        {
            await foreach (var message in _outbound.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                if (_socket.State != WebSocketState.Open)
                {
                    break;
                }

                var bytes = Encoding.UTF8.GetBytes(message);
                await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try
                {
                    await _socket.CloseOutputAsync((WebSocketCloseStatus)_closeCode, _closeReason,
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception caughtException) when (caughtException is WebSocketException or IOException
                                                              or ObjectDisposedException or InvalidOperationException
                                                              or ArgumentException)
                {
                    // 对端已断开时忽略关闭握手失败。
                }
            }
        }
        catch (Exception caughtException) when (caughtException is WebSocketException or IOException
                                                      or OperationCanceledException or ObjectDisposedException
                                                      or InvalidOperationException)
        {
            // 连接中断或主动清理：由 finally 统一释放资源。
        }
        finally
        {
            Cleanup();
        }
    }

    private async Task ReadLoopAsync()
    {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        try
        {
            while (_socket.State == WebSocketState.Open && !_cts.IsCancellationRequested)
            {
                var result = await _socket.ReceiveAsync(buffer.AsMemory(), _cts.Token).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                if (result.MessageType is not (WebSocketMessageType.Text or WebSocketMessageType.Binary))
                {
                    continue;
                }

                if (message.Length + result.Count > GuiWebProtocol.MaxInboundFrameBytes)
                {
                    Close((int)WebSocketCloseStatus.MessageTooBig, "frame too large");
                    break;
                }

                message.Write(buffer, 0, result.Count);
                if (result.EndOfMessage)
                {
                    var payload = message.ToArray();
                    message.SetLength(0);
                    try
                    {
                        _onMessage(this, payload);
                    }
                    catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                    {
                        // 单帧处理错误不影响连接循环
                    }
                }
            }
        }
        catch (Exception caughtException) when (caughtException is WebSocketException or IOException
                                                      or OperationCanceledException or ObjectDisposedException
                                                      or InvalidOperationException)
        {
            // 连接中断或主动清理。
        }
        finally
        {
            Close(1000, string.Empty);
            if (Volatile.Read(ref _started) == 0)
            {
                Cleanup();
            }
        }
    }

    private void Cleanup()
    {
        if (Interlocked.Exchange(ref _cleanupDone, 1) != 0)
        {
            return;
        }

        Interlocked.Exchange(ref _state, 2);
        _outbound.Writer.TryComplete();
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已释放
        }

        try
        {
            _socket.Dispose();
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 忽略释放错误
        }

        try
        {
            _client.Dispose();
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 忽略释放错误
        }

        try
        {
            _onClosed(this);
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 回调异常不影响清理
        }
    }
}
