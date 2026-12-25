using System.Net.WebSockets;

namespace Old8Lang.NetLib;

/// <summary>
/// WebSocket客户端类，用于WebSocket通信
/// </summary>
public class WebSocketClient : IAsyncDisposable
{
    private readonly ClientWebSocket _client;
    private readonly string _url;
    private Action<string>? _textMessageReceivedHandler;
    private Action<byte[]>? _binaryMessageReceivedHandler;
    private Action<string>? _connectedHandler;
    private Action<string>? _disconnectedHandler;
    private Action<Exception>? _errorHandler;
    private CancellationTokenSource? _cts;
    private Task? _receiveTask;
    private readonly object _disposeLock = new();
    private Task? _disposeTask;
    private static readonly AsyncLocal<ReceiveCallbackContext?> CurrentReceiveCallback = new();

    private sealed class ReceiveCallbackContext(WebSocketClient client)
    {
        public WebSocketClient Client { get; } = client;
        public bool Active { get; set; } = true;
    }

    /// <summary>
    /// 获取客户端连接状态
    /// </summary>
    public bool IsConnected { get; private set; }

    /// <summary>
    /// 构造函数
    /// </summary>
    public WebSocketClient(string url)
    {
        _url = url;
        _client = new ClientWebSocket();
    }

    /// <summary>
    /// 连接到WebSocket服务器
    /// </summary>
    public async Task ConnectAsync(Dictionary<string, string>? headers = null)
    {
        CancellationTokenSource cancellation;
        lock (_disposeLock)
        {
            ObjectDisposedException.ThrowIf(_disposeTask is not null, this);
            _cts = cancellation = new CancellationTokenSource();
        }

        // 添加自定义头
        if (headers != null)
        {
            foreach (var header in headers)
            {
                // 只添加允许的自定义头（WebSocket协议限制）
                if (header.Key.StartsWith("Sec-WebSocket-", StringComparison.OrdinalIgnoreCase) ||
                    header.Key.StartsWith("Authorization", StringComparison.OrdinalIgnoreCase) ||
                    header.Key.Equals("Origin", StringComparison.OrdinalIgnoreCase))
                {
                    _client.Options.SetRequestHeader(header.Key, header.Value);
                }
            }
        }

        await _client.ConnectAsync(new Uri(_url), cancellation.Token);
        lock (_disposeLock)
        {
            ObjectDisposedException.ThrowIf(_disposeTask is not null, this);
            IsConnected = true;
        }
        try
        {
            _connectedHandler?.Invoke("Connected to WebSocket server");
        }
        catch
        {
            // 接收循环尚未启动，连接不可用，不能继续报告为已连接。
            IsConnected = false;
            _client.Abort();
            throw;
        }

        // 启动接收循环
        // 先发布任务再启动循环，确保回调内释放时可以找到正在运行的接收任务。
        lock (_disposeLock)
        {
            ObjectDisposedException.ThrowIf(_disposeTask is not null, this);
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _receiveTask = StartReceiveLoopAsync(start.Task);
            start.SetResult();
        }
    }

    private async Task StartReceiveLoopAsync(Task start)
    {
        await start;
        await ReceiveLoopAsync();
    }

    private void InvokeReceiveCallback(Action callback)
    {
        var previous = CurrentReceiveCallback.Value;
        var context = new ReceiveCallbackContext(this);
        CurrentReceiveCallback.Value = context;
        try { callback(); }
        finally
        {
            context.Active = false;
            CurrentReceiveCallback.Value = previous;
        }
    }

    /// <summary>
    /// 接收消息循环
    /// </summary>
    private async Task ReceiveLoopAsync()
    {
        var buffer = new byte[1024 * 4];
        var segment = new ArraySegment<byte>(buffer);
        var messageBytes = new List<byte>();

        try
        {
            while (_client.State == WebSocketState.Open && !_cts!.IsCancellationRequested)
            {
                var result = await _client.ReceiveAsync(segment, _cts.Token);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await _client.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
                    IsConnected = false;
                    InvokeReceiveCallback(() => _disconnectedHandler?.Invoke("WebSocket connection closed"));
                    break;
                }

                if (result.Count > 0)
                {
                    // 收集消息数据
                    messageBytes.AddRange(segment.Take(result.Count));

                }

                // 空消息和空的最后分片也必须完成消息派发。
                if (result.EndOfMessage)
                {
                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        var message = System.Text.Encoding.UTF8.GetString([.. messageBytes]);
                        InvokeReceiveCallback(() => _textMessageReceivedHandler?.Invoke(message));
                    }
                    else if (result.MessageType == WebSocketMessageType.Binary)
                    {
                        var binary = messageBytes.ToArray();
                        InvokeReceiveCallback(() => _binaryMessageReceivedHandler?.Invoke(binary));
                    }

                    messageBytes.Clear();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 正常取消，不处理
        }
        catch (WebSocketException) when (_cts?.IsCancellationRequested == true)
        {
            // 释放时中止底层套接字也可能以 WebSocketException 结束读取。
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or System.Net.Sockets.SocketException or WebSocketException or System.Net.HttpListenerException or InvalidOperationException) {
            InvokeReceiveCallback(() => _errorHandler?.Invoke(ex));
            IsConnected = false;
            InvokeReceiveCallback(() => _disconnectedHandler?.Invoke($"WebSocket error: {ex.Message}"));
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 消息处理函数自身的错误：接收已经停止，状态必须随之更新。没有错误处理函数时保留在接收任务中，释放时抛出。
            IsConnected = false;
            var errorHandler = _errorHandler;
            if (errorHandler is not null) InvokeReceiveCallback(() => errorHandler(ex));
            InvokeReceiveCallback(() => _disconnectedHandler?.Invoke("WebSocket error: message handler failed"));
            if (errorHandler is null) throw;
        }
    }

    /// <summary>
    /// 发送文本消息
    /// </summary>
    public async Task SendAsync(string message)
    {
        if (!IsConnected || _client.State != WebSocketState.Open)
        {
            throw new InvalidOperationException("WebSocket client is not connected");
        }

        byte[] buffer = System.Text.Encoding.UTF8.GetBytes(message);
        var segment = new ArraySegment<byte>(buffer);
        await _client.SendAsync(segment, WebSocketMessageType.Text, true, _cts!.Token);
    }

    /// <summary>
    /// 发送二进制消息
    /// </summary>
    public async Task SendBinaryAsync(byte[] data)
    {
        if (!IsConnected || _client.State != WebSocketState.Open)
        {
            throw new InvalidOperationException("WebSocket client is not connected");
        }

        if (data == null)
        {
            throw new ArgumentNullException(nameof(data), "二进制数据不能为空");
        }

        var segment = new ArraySegment<byte>(data);
        await _client.SendAsync(segment, WebSocketMessageType.Binary, true, _cts!.Token);
    }

    /// <summary>
    /// 断开连接
    /// </summary>
    public async Task DisconnectAsync()
    {
        if (IsConnected)
        {
            await _cts!.CancelAsync();

            if (_client.State == WebSocketState.Open)
            {
                await _client.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
            }

            IsConnected = false;
            _disconnectedHandler?.Invoke("Disconnected from WebSocket server");
        }
    }

    /// <summary>
    /// 设置文本消息接收事件处理程序
    /// </summary>
    public void SetTextMessageReceivedHandler(Action<string> handler)
    {
        _textMessageReceivedHandler = handler;
    }

    /// <summary>
    /// 设置二进制消息接收事件处理程序
    /// </summary>
    public void SetBinaryMessageReceivedHandler(Action<byte[]> handler)
    {
        _binaryMessageReceivedHandler = handler;
    }

    /// <summary>
    /// 设置消息接收事件处理程序（兼容旧版本）
    /// </summary>
    public void SetMessageReceivedHandler(Action<string> handler)
    {
        _textMessageReceivedHandler = handler;
    }

    /// <summary>
    /// 设置连接事件处理程序
    /// </summary>
    public void SetConnectedHandler(Action<string> handler)
    {
        _connectedHandler = handler;
    }

    /// <summary>
    /// 设置断开连接事件处理程序
    /// </summary>
    public void SetDisconnectedHandler(Action<string> handler)
    {
        _disconnectedHandler = handler;
    }

    /// <summary>
    /// 设置错误事件处理程序
    /// </summary>
    public void SetErrorHandler(Action<Exception> handler)
    {
        _errorHandler = handler;
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public ValueTask DisposeAsync()
    {
        Task disposeTask;
        lock (_disposeLock)
        {
            disposeTask = _disposeTask ??= DisposeCoreAsync();
        }

        // 接收回调可能同步等待释放；不让它等待包含该回调的接收任务。
        var callback = CurrentReceiveCallback.Value;
        return callback is { Active: true } && ReferenceEquals(callback.Client, this)
            ? ValueTask.CompletedTask
            : new ValueTask(disposeTask);
    }

    private async Task DisposeCoreAsync()
    {
        var cancellation = _cts;
        var receiveTask = _receiveTask;
        try
        {
            if (cancellation is not null)
                await cancellation.CancelAsync();
        }
        finally
        {
            IsConnected = false;
            _client.Abort();
            _client.Dispose();
        }

        try
        {
            if (receiveTask is not null)
                await receiveTask;
        }
        catch (OperationCanceledException) when (cancellation?.IsCancellationRequested == true)
        {
            // 取消接收是释放的一部分。
        }
        finally
        {
            cancellation?.Dispose();
        }
    }
}
