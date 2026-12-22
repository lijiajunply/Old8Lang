using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Old8Lang.NetLib;

/// <summary>
/// 传输无关的 HTTP 请求快照（仅包含当次请求数据，不暴露底层网络连接或宿主对象）
/// </summary>
public sealed record WebApiRequestSnapshot(
    string Method,
    string Path,
    string ContentType,
    string BodyText,
    IReadOnlyDictionary<string, string> Headers);

/// <summary>
/// 传输无关的 HTTP 响应快照
/// </summary>
public sealed record WebApiResponseSnapshot(
    int StatusCode,
    string? ContentType,
    byte[] BodyBytes,
    string? AllowHeader = null)
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static WebApiResponseSnapshot PlainText(string text, int statusCode = 200) =>
        new(statusCode, "text/plain; charset=utf-8", Utf8NoBom.GetBytes(text));

    public static WebApiResponseSnapshot Json(string json, int statusCode = 200) =>
        new(statusCode, "application/json; charset=utf-8", Utf8NoBom.GetBytes(json));

    public static WebApiResponseSnapshot JsonError(int statusCode, string message, string? allowHeader = null) =>
        new(statusCode, "application/json; charset=utf-8",
            Utf8NoBom.GetBytes(JsonSerializer.Serialize(new { error = message })),
            allowHeader);

    public static WebApiResponseSnapshot NoContent() =>
        new(204, null, []);
}

/// <summary>
/// 轻量级 HTTP WebAPI 服务端（基于 .NET 内置 HttpListener，零 ASP.NET Core 依赖）。
/// 网络线程读取请求快照并投入有界队列，拥有者线程在 Run() 中串行消费并执行路由处理器。
/// </summary>
public sealed class WebApiHttpServer : IDisposable
{
    public const int DefaultMaxQueueSize = 64;
    public const int DefaultMaxRequestBodyBytes = 1024 * 1024; // 1 MiB

    private static readonly HashSet<string> SupportedMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "GET",
        "POST"
    };

    private readonly Dictionary<string, Dictionary<string, Func<WebApiRequestSnapshot, WebApiResponseSnapshot>>> _routes
        = new(StringComparer.Ordinal);
    private static readonly TimeSpan ShutdownDrainIdle = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan ShutdownDrainTimeout = TimeSpan.FromSeconds(1);
    private readonly int _maxQueueSize;
    private readonly int _maxRequestBodyBytes;
    private readonly object _stateLock = new();
    private readonly ConcurrentDictionary<int, Task> _inFlightHandlers = new();
    private int _nextRequestId;

    private HttpListener? _listener;
    private BlockingCollection<PendingRequest>? _queue;
    private CancellationTokenSource? _stopCts;
    private bool _started;
    private volatile bool _stopping;
    private bool _disposed;

    public int MaxQueueSize => _maxQueueSize;
    public int MaxRequestBodyBytes => _maxRequestBodyBytes;
    public bool IsRunning => _started && !_stopping;

    public WebApiHttpServer(
        int maxQueueSize = DefaultMaxQueueSize,
        int maxRequestBodyBytes = DefaultMaxRequestBodyBytes)
    {
        if (maxQueueSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxQueueSize), "队列容量必须大于 0。");
        }

        if (maxRequestBodyBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRequestBodyBytes), "请求体上限必须大于 0。");
        }

        _maxQueueSize = maxQueueSize;
        _maxRequestBodyBytes = maxRequestBodyBytes;
    }

    /// <summary>
    /// 注册精确路径路由（启动前调用；重复注册或启动后注册将抛出异常）
    /// </summary>
    public void RegisterRoute(
        string method,
        string path,
        Func<WebApiRequestSnapshot, WebApiResponseSnapshot> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (string.IsNullOrWhiteSpace(method) || !SupportedMethods.Contains(method))
        {
            throw new ArgumentException($"首版仅支持 GET 和 POST 方法，不支持 '{method}'。", nameof(method));
        }

        var normalizedMethod = method.ToUpperInvariant();
        var normalizedPath = NormalizeRoutePath(path);

        lock (_stateLock)
        {
            if (_started)
            {
                throw new InvalidOperationException("服务已启动，路由表已冻结，无法继续注册路由。");
            }

            if (!_routes.TryGetValue(normalizedPath, out var methods))
            {
                methods = new Dictionary<string, Func<WebApiRequestSnapshot, WebApiResponseSnapshot>>(StringComparer.OrdinalIgnoreCase);
                _routes[normalizedPath] = methods;
            }

            if (methods.ContainsKey(normalizedMethod))
            {
                throw new InvalidOperationException($"路由 '{normalizedMethod} {normalizedPath}' 已注册，禁止重复注册。");
            }

            methods[normalizedMethod] = handler;
        }
    }

    /// <summary>
    /// 阻塞启动 HTTP 监听并在当前（拥有者）线程串行消费请求队列，直至收到 Stop() 或取消信号。
    /// </summary>
    public void Run(
        string host,
        int port,
        Action? onStarted = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ArgumentException("监听主机地址不能为空。", nameof(host));
        }

        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), $"端口号 {port} 超出有效范围 1..65535。");
        }

        HttpListener listener;
        BlockingCollection<PendingRequest> queue;
        CancellationTokenSource stopCts;

        lock (_stateLock)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(WebApiHttpServer));
            }

            if (_started)
            {
                throw new InvalidOperationException("服务已在运行中。");
            }

            listener = new HttpListener();
            var prefix = $"http://{host.Trim()}:{port}/";
            listener.Prefixes.Add(prefix);

            try
            {
                listener.Start();
            }
            catch (Exception ex)
            {
                try { listener.Close(); } catch (Exception caughtException) when (caughtException is IOException or ObjectDisposedException or OperationCanceledException or SocketException or System.Net.WebSockets.WebSocketException or HttpListenerException or InvalidOperationException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
                throw new InvalidOperationException(
                    $"无法在 {prefix} 启动 HTTP 服务（端口可能已被占用或无监听权限）: {ex.Message}", ex);
            }

            queue = new BlockingCollection<PendingRequest>(_maxQueueSize);
            stopCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            _listener = listener;
            _queue = queue;
            _stopCts = stopCts;
            _started = true;
            _stopping = false;
        }

        using var reg = cancellationToken.Register(Stop);

        // ReSharper disable AccessToDisposedClosure // Dispose 会先取消并等待 acceptTask 结束，再释放 listener/stopCts
        var acceptTask = Task.Run(() => AcceptLoopAsync(listener, queue, stopCts.Token));
        // ReSharper restore AccessToDisposedClosure

        try
        {
            onStarted?.Invoke();

            // 拥有者线程串行消费队列
            while (!stopCts.IsCancellationRequested)
            {
                PendingRequest pending;
                try
                {
                    if (!queue.TryTake(out pending!, Timeout.Infinite, stopCts.Token))
                    {
                        break;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (InvalidOperationException)
                {
                    break;
                }

                if (pending.ClientDisconnected)
                {
                    pending.TryComplete(WebApiResponseSnapshot.JsonError(503, "Service Unavailable"));
                    continue;
                }

                try
                {
                    var response = pending.Handler(pending.Request);
                    pending.TryComplete(response);
                }
                catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) {
                    // 路由处理器隔离边界：用户脚本路由回调可抛任意语言/宿主异常，统一转 500 且不泄漏内部消息。
                    pending.TryComplete(WebApiResponseSnapshot.JsonError(500, "Internal Server Error"));
                }
            }
        }
        finally
        {
            Stop();

            // 排空队列中尚未执行的请求，确保所有挂起的 HTTP 连接立即得到 503
            while (queue.TryTake(out var leftover))
            {
                leftover.TryComplete(WebApiResponseSnapshot.JsonError(503, "Service Unavailable"));
            }

            try
            {
                acceptTask.Wait(TimeSpan.FromSeconds(2));
            }
            catch (Exception caughtException) when (caughtException is AggregateException)
            {
                // 忽略退出等待异常
            }

            // 等待正在写回响应的在途连接刷完输出流后再关闭监听器
            var inFlight = _inFlightHandlers.Values.ToArray();
            if (inFlight.Length > 0)
            {
                try
                {
                    Task.WhenAll(inFlight).Wait(TimeSpan.FromSeconds(2));
                }
                catch (Exception caughtException) when (caughtException is AggregateException)
                {
                    // 忽略在途连接等待异常
                }
            }

            lock (_stateLock)
            {
                try { listener.Close(); } catch (Exception caughtException) when (caughtException is IOException or ObjectDisposedException or OperationCanceledException or SocketException or System.Net.WebSockets.WebSocketException or HttpListenerException or InvalidOperationException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
                if (ReferenceEquals(_listener, listener)) _listener = null;
                if (ReferenceEquals(_queue, queue)) _queue = null;
                if (ReferenceEquals(_stopCts, stopCts)) _stopCts = null;
                _started = false;
                _stopping = false;
            }

            queue.Dispose();
            stopCts.Dispose();
        }
    }

    /// <summary>
    /// 请求停止服务（线程安全、可重复调用；在回调内部调用时仅发信号不等待自身）
    /// </summary>
    public void Stop()
    {
        BlockingCollection<PendingRequest>? queue;
        CancellationTokenSource? stopCts;

        lock (_stateLock)
        {
            if (_stopping || !_started)
            {
                return;
            }

            _stopping = true;
            queue = _queue;
            stopCts = _stopCts;
        }

        try { stopCts?.Cancel(); } catch (Exception caughtException) when (caughtException is ObjectDisposedException or AggregateException or InvalidOperationException or IOException or SocketException or OperationCanceledException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
        try { queue?.CompleteAdding(); } catch (Exception caughtException) when (caughtException is ObjectDisposedException or AggregateException or InvalidOperationException or IOException or SocketException or OperationCanceledException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
    }

    public void Dispose()
    {
        Stop();
        lock (_stateLock)
        {
            _disposed = true;
        }
    }

    /// <summary>
    /// 请求操作系统分配一个当前可用的 IPv4 回环临时端口（仅供测试基础设施使用）
    /// </summary>
    public static int FindAvailableLoopbackPort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }

    private async Task AcceptLoopAsync(
        HttpListener listener,
        BlockingCollection<PendingRequest> queue,
        CancellationToken ct)
    {
        var stopSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stopRegistration = ct.Register(
            static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
            stopSignal);

        Task<HttpListenerContext>? pendingGet = null;
        DateTime? drainDeadline = null;

        while (listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                if (pendingGet is null)
                {
                    pendingGet = listener.GetContextAsync();
                    _ = pendingGet.ContinueWith(
                        static t => _ = t.Exception,
                        CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted,
                        TaskScheduler.Default);
                }

                if (!ct.IsCancellationRequested)
                {
                    var completed = await Task.WhenAny(pendingGet, stopSignal.Task).ConfigureAwait(false);
                    if (completed != pendingGet)
                    {
                        continue;
                    }
                }
                else
                {
                    // 停止后不丢弃已进入 HttpListener 队列的上下文：
                    // 继续取出并交给统一路径返回 503，空闲窗口结束或超时后才退出接受循环。
                    drainDeadline ??= DateTime.UtcNow + ShutdownDrainTimeout;
                    var remaining = drainDeadline.Value - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero)
                    {
                        break;
                    }

                    var wait = remaining < ShutdownDrainIdle ? remaining : ShutdownDrainIdle;
                    var idle = Task.Delay(wait);
                    var completed = await Task.WhenAny(pendingGet, idle).ConfigureAwait(false);
                    if (completed != pendingGet)
                    {
                        break;
                    }
                }

                context = await pendingGet.ConfigureAwait(false);
                pendingGet = null;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (InvalidOperationException)
            {
                break;
            }

            var reqId = Interlocked.Increment(ref _nextRequestId);
            var handlerTask = HandleIncomingContextAsync(context, queue, ct);
            _inFlightHandlers[reqId] = handlerTask;
            _ = handlerTask.ContinueWith(
                _ => _inFlightHandlers.TryRemove(reqId, out Task? _),
                TaskScheduler.Default);
        }
    }

    private async Task HandleIncomingContextAsync(
        HttpListenerContext context,
        BlockingCollection<PendingRequest> queue,
        CancellationToken ct)
    {
        try
        {
            var req = context.Request;
            var path = NormalizeRoutePath(req.Url?.AbsolutePath ?? "/");
            var method = req.HttpMethod.ToUpperInvariant();

            // 1. 路由查找（404 / 405）
            if (!_routes.TryGetValue(path, out var methodMap))
            {
                await WriteResponseAsync(context.Response, WebApiResponseSnapshot.JsonError(404, "Not Found"))
                    .ConfigureAwait(false);
                return;
            }

            if (!methodMap.TryGetValue(method, out var handler))
            {
                var allow = string.Join(", ", methodMap.Keys.OrderBy(k => k, StringComparer.Ordinal));
                await WriteResponseAsync(context.Response, WebApiResponseSnapshot.JsonError(405, "Method Not Allowed", allow))
                    .ConfigureAwait(false);
                return;
            }

            if (ct.IsCancellationRequested || _stopping)
            {
                await WriteResponseAsync(context.Response, WebApiResponseSnapshot.JsonError(503, "Service Unavailable"))
                    .ConfigureAwait(false);
                return;
            }

            // 2. 读取并限制请求体大小（覆盖无 Content-Length 的 chunked 传输）
            if (req.ContentLength64 > _maxRequestBodyBytes)
            {
                context.Response.KeepAlive = false;
                await WriteResponseAsync(context.Response, WebApiResponseSnapshot.JsonError(413, "Payload Too Large"))
                    .ConfigureAwait(false);
                // 小幅超限时适度排空避免内核向仍在发送的客户端发出 TCP RST（Broken pipe）
                if (req.ContentLength64 <= (long)_maxRequestBodyBytes * 4)
                {
                    await DrainStreamBoundedAsync(req.InputStream, _maxRequestBodyBytes * 4, ct).ConfigureAwait(false);
                }
                return;
            }

            string bodyText;
            var (bodyOk, bodyBytes) = await ReadBodyLimitedAsync(req.InputStream, _maxRequestBodyBytes, ct)
                .ConfigureAwait(false);
            if (!bodyOk)
            {
                context.Response.KeepAlive = false;
                await WriteResponseAsync(context.Response, WebApiResponseSnapshot.JsonError(413, "Payload Too Large"))
                    .ConfigureAwait(false);
                await DrainStreamBoundedAsync(req.InputStream, _maxRequestBodyBytes * 2, ct).ConfigureAwait(false);
                return;
            }

            bodyText = bodyBytes.Length == 0 ? string.Empty : Encoding.UTF8.GetString(bodyBytes);

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string? key in req.Headers.AllKeys)
            {
                if (!string.IsNullOrEmpty(key))
                {
                    headers[key] = req.Headers[key] ?? string.Empty;
                }
            }

            var snapshot = new WebApiRequestSnapshot(
                Method: method,
                Path: path,
                ContentType: req.ContentType ?? string.Empty,
                BodyText: bodyText,
                Headers: headers);

            // 3. 投递到有界队列（满或停止时直接返回 503）
            var pending = new PendingRequest(snapshot, handler);
            var enqueued = false;
            try
            {
                if (!ct.IsCancellationRequested && !_stopping)
                {
                    enqueued = queue.TryAdd(pending);
                }
            }
            catch (InvalidOperationException)
            {
                enqueued = false;
            }

            if (!enqueued)
            {
                await WriteResponseAsync(context.Response, WebApiResponseSnapshot.JsonError(503, "Service Unavailable"))
                    .ConfigureAwait(false);
                return;
            }

            // 4. 等待拥有者线程执行完毕后写回响应（不在停止信号时强行截断，由拥有者线程保证全部请求要么正常完成要么返回 503）
            var response = await pending.Completion.Task.ConfigureAwait(false);
            await WriteResponseAsync(context.Response, response).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            try
            {
                await WriteResponseAsync(context.Response, WebApiResponseSnapshot.JsonError(503, "Service Unavailable"))
                    .ConfigureAwait(false);
            }
            catch (Exception caughtException) when (caughtException is IOException or ObjectDisposedException or OperationCanceledException or SocketException or System.Net.WebSockets.WebSocketException or HttpListenerException or InvalidOperationException) {
                // 客户端可能已断开连接或响应已提交
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or ObjectDisposedException or OperationCanceledException or SocketException or System.Net.WebSockets.WebSocketException or HttpListenerException or InvalidOperationException) {
            try
            {
                await WriteResponseAsync(context.Response, WebApiResponseSnapshot.JsonError(500, "Internal Server Error"))
                    .ConfigureAwait(false);
            }
            catch (Exception netException) when (netException is IOException or ObjectDisposedException or OperationCanceledException or SocketException or System.Net.WebSockets.WebSocketException or HttpListenerException or InvalidOperationException) {
                // 客户端可能已断开连接
            }
        }
        finally
        {
            try { context.Response.Close(); } catch (Exception caughtException) when (caughtException is ObjectDisposedException or AggregateException or InvalidOperationException or IOException or SocketException or OperationCanceledException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
        }
    }

    private static async Task<(bool WithinLimit, byte[] Bytes)> ReadBodyLimitedAsync(
        Stream inputStream,
        int maxBytes,
        CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        var total = 0;

        while (true)
        {
            var read = await inputStream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                return (false, []);
            }

            ms.Write(buffer, 0, read);
        }

        return (true, ms.ToArray());
    }

    private static async Task DrainStreamBoundedAsync(Stream stream, int maxDrainBytes, CancellationToken ct)
    {
        try
        {
            var buffer = new byte[8192];
            var drained = 0;
            while (drained < maxDrainBytes)
            {
                var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read == 0) break;
                drained += read;
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or ObjectDisposedException or OperationCanceledException or SocketException or System.Net.WebSockets.WebSocketException or HttpListenerException or InvalidOperationException) {
            // 客户端可能已断开
        }
    }

    private static async Task WriteResponseAsync(HttpListenerResponse httpResponse, WebApiResponseSnapshot snapshot)
    {
        httpResponse.StatusCode = snapshot.StatusCode;
        if (!string.IsNullOrEmpty(snapshot.AllowHeader))
        {
            httpResponse.Headers["Allow"] = snapshot.AllowHeader;
        }

        if (!string.IsNullOrEmpty(snapshot.ContentType))
        {
            httpResponse.ContentType = snapshot.ContentType;
        }

        httpResponse.ContentLength64 = snapshot.BodyBytes.Length;
        if (snapshot.BodyBytes.Length > 0)
        {
            await httpResponse.OutputStream.WriteAsync(snapshot.BodyBytes).ConfigureAwait(false);
        }
    }

    private static string NormalizeRoutePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("路由路径不能为空。", nameof(path));
        }

        var trimmed = path.Trim();
        var qIdx = trimmed.IndexOf('?');
        if (qIdx >= 0)
        {
            trimmed = trimmed[..qIdx];
        }

        if (!trimmed.StartsWith('/'))
        {
            trimmed = "/" + trimmed;
        }

        return trimmed;
    }

    private sealed class PendingRequest(
        WebApiRequestSnapshot request,
        Func<WebApiRequestSnapshot, WebApiResponseSnapshot> handler)
    {
        private int _disconnected;

        public WebApiRequestSnapshot Request { get; } = request;
        public Func<WebApiRequestSnapshot, WebApiResponseSnapshot> Handler { get; } = handler;
        public TaskCompletionSource<WebApiResponseSnapshot> Completion { get; }
            = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool ClientDisconnected => Volatile.Read(ref _disconnected) != 0;

        public void MarkDisconnected() => Interlocked.Exchange(ref _disconnected, 1);

        public void TryComplete(WebApiResponseSnapshot response) => Completion.TrySetResult(response);
    }
}
