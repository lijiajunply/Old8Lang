using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Old8Lang.GuiLib.Web;

namespace Old8Lang.GuiLib.Web.Local;

/// <summary>
/// 形态 1A 本机 Web GUI 桌面：回环 HTTP/1.1 + WebSocket 把 <see cref="WebRenderHost"/> 的协议帧驱动浏览器 DOM。
/// 支持同步阻塞 <c>Gui.Run</c>、多窗口、刷新重连宽限期与多标签接管。
/// </summary>
public sealed partial class LocalWebGuiDesktop : IGuiDesktop, IDisposable
{
    private sealed class WindowEntry(WebRenderHost host, GuiSession session)
    {
        public WebRenderHost Host { get; } = host;
        public GuiSession Session { get; } = session;
        public bool Active { get; set; } = true;
    }

    private readonly int _requestedPort;
    private readonly bool _openBrowser;
    private readonly TextWriter _urlWriter;
    private readonly List<WindowEntry> _windows = [];
    private readonly Lock _windowLock = new();

    private BlockingCollection<Action> _uiQueue = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _acceptCts;
    private Task? _acceptTask;
    private WebSocketClientConnection? _activeConnection;
    private int _disconnectGeneration;
    private int _nextWindowId;
    private volatile bool _running;
    private volatile bool _acceptingPosts;
    private volatile bool _disposed;
    private string _tokenHex = string.Empty;
    private string _mainWindowId = string.Empty;
    private GuiSession? _mainSession;
    private int _invalidFrameCount;

    /// <summary>实际监听的端口（构造传入 0 时由操作系统分配）。</summary>
    public int Port { get; private set; }

    /// <summary>本次会话的启动 URL（含初始 Token）。</summary>
    public string? LaunchUrl { get; private set; }

    /// <summary>被忽略/校验失败的入站畸形帧数量（诊断用）。</summary>
    public int InvalidFrameCount => Volatile.Read(ref _invalidFrameCount);

    /// <summary>
    /// 创建本机 Web 桌面。
    /// </summary>
    /// <param name="port">期望端口；0 表示由操作系统分配。</param>
    /// <param name="openBrowser">是否自动打开浏览器；false 时 URL 只写入 <paramref name="urlWriter"/>（默认 stderr）。</param>
    /// <param name="urlWriter">URL 输出目标；默认标准错误，绝不污染脚本 stdout。</param>
    public LocalWebGuiDesktop(int port = 0, bool openBrowser = true, TextWriter? urlWriter = null)
    {
        if (port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "端口必须在 0..65535 之间");
        }

        _requestedPort = port;
        _openBrowser = openBrowser;
        _urlWriter = urlWriter ?? Console.Error;
    }

    /// <inheritdoc />
    public void Run(string title, GuiSession session)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(session);

        if (_running)
        {
            throw new GuiException("Gui.Run: 不支持嵌套 Run，也不支持在同一 Web 桌面实例上重复启动");
        }

        _running = true;
        _acceptingPosts = true;
        _uiQueue = new BlockingCollection<Action>();
        _tokenHex = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        _mainSession = session;
        var acceptCts = new CancellationTokenSource();
        _acceptCts = acceptCts;
        ConsoleCancelEventHandler cancelHandler = (_, e) =>
        {
            e.Cancel = true;
            Post(() => session.Close());
        };

        try
        {
            var host = new WebRenderHost(NextWindowId(), session, EnqueueOutbound) { Title = title };
            _mainWindowId = host.WindowId;
            session.AttachHost(host);
            AddWindow(host, session);

            // 首渲染失败禁止打开浏览器并立即关闭监听（此时尚未开始监听）。
            session.Start();
            if (session.Error is not null)
            {
                ExceptionDispatchInfo.Capture(session.Error).Throw();
            }

            StartListener();
            LaunchUrl = $"http://127.0.0.1:{Port}/?token={_tokenHex}";
            Console.CancelKeyPress += cancelHandler;
            try
            {
                if (_openBrowser)
                {
                    TryOpenBrowser(LaunchUrl);
                }
                else
                {
                    _urlWriter.WriteLine(LaunchUrl);
                    _urlWriter.Flush();
                }

                RunEventLoop(session);
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
            }
        }
        finally
        {
            Cleanup();
        }
    }

    /// <inheritdoc />
    public void OpenWindow(string title, GuiSession session)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(session);
        var host = new WebRenderHost(NextWindowId(), session, EnqueueOutbound) { Title = title };
        session.AttachHost(host);
        AddWindow(host, session);
        session.Start();
        if (session.Error is not null)
        {
            ExceptionDispatchInfo.Capture(session.Error).Throw();
        }
    }

    /// <inheritdoc />
    public void Post(Action action) => _ = TryPost(action);

    /// <summary>尝试把操作排入界面线程队列；返回 false 表示队列已进入关闭/释放阶段。</summary>
    public bool TryPost(Action action)
    {
        if (action is null || !_acceptingPosts)
        {
            return false;
        }

        try
        {
            _uiQueue.Add(action);
            return true;
        }
        catch (Exception caughtException) when (caughtException is InvalidOperationException or ObjectDisposedException)
        {
            // 事件循环退出后到达的操作按契约静默丢弃。
            return false;
        }
    }

    /// <summary>在 UI 线程关闭主会话（供测试与信号处理使用）。</summary>
    public void RequestClose() => Post(() => _mainSession?.Close());

    private void RunEventLoop(GuiSession mainSession)
    {
        while (_running && !mainSession.IsClosed)
        {
            if (!_uiQueue.TryTake(out var action, Timeout.Infinite))
            {
                break;
            }

            try
            {
                action();
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                Trace.WriteLine($"[Old8Lang Web GUI] UI 操作失败: {caughtException.Message}");
            }
        }

        // 处理退出前已排队的关闭/清理动作。
        while (_uiQueue.TryTake(out var pending))
        {
            try
            {
                pending();
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                Trace.WriteLine($"[Old8Lang Web GUI] UI 清理失败: {caughtException.Message}");
            }
        }
    }

    private WindowEntry AddWindow(WebRenderHost host, GuiSession session)
    {
        var entry = new WindowEntry(host, session);
        lock (_windowLock)
        {
            _windows.Add(entry);
        }

        session.Closed += _ => Post(() => OnSessionClosed(entry));
        return entry;
    }

    private void OnSessionClosed(WindowEntry entry)
    {
        if (!entry.Active)
        {
            return;
        }

        entry.Active = false;
        lock (_windowLock)
        {
            _windows.Remove(entry);
        }

        if (entry.Session.Error is { } error)
        {
            EnqueueOutbound(GuiWebProtocol.Error(entry.Host.WindowId, error.Message));
        }
    }

    private string NextWindowId() => $"w{Interlocked.Increment(ref _nextWindowId)}";

    private void EnqueueOutbound(GuiOutboundMessage frame)
    {
        if (_disposed)
        {
            return;
        }

        var connection = _activeConnection;
        connection?.Enqueue(GuiWebProtocol.SerializeOutbound(frame));
    }

    private void AttachConnection(WebSocketClientConnection connection)
    {
        if (!_running)
        {
            connection.Close(1001, "session ended");
            return;
        }

        Interlocked.Increment(ref _disconnectGeneration);
        var previous = _activeConnection;
        _activeConnection = connection;
        if (previous is not null && !ReferenceEquals(previous, connection))
        {
            previous.Close(4000, "replaced by newer tab");
        }

        List<WindowEntry> snapshot;
        lock (_windowLock)
        {
            snapshot = [.. _windows];
        }

        foreach (var window in snapshot)
        {
            if (window.Active && !window.Session.IsClosed)
            {
                var mount = window.Host.CreateMountSnapshot();
                if (mount.Root is not null)
                {
                    connection.Enqueue(GuiWebProtocol.SerializeOutbound(mount));
                }
            }
        }

        connection.Start();
    }

    private void OnConnectionClosed(WebSocketClientConnection connection)
    {
        Post(() =>
        {
            if (!ReferenceEquals(_activeConnection, connection))
            {
                return;
            }

            _activeConnection = null;
            var generation = Interlocked.Increment(ref _disconnectGeneration);
            _ = Task.Delay(TimeSpan.FromSeconds(1.5)).ContinueWith(_ =>
            {
                Post(() =>
                {
                    if (_running && _activeConnection is null &&
                        generation == Volatile.Read(ref _disconnectGeneration))
                    {
                        _mainSession?.Close();
                    }
                });
            }, TaskScheduler.Default);
        });
    }

    private void HandleInboundFrame(GuiInboundMessage frame)
    {
        WindowEntry? target;
        lock (_windowLock)
        {
            target = _windows.FirstOrDefault(window => window.Host.WindowId == frame.WindowId);
        }

        if (target is null || !target.Active || target.Session.IsClosed)
        {
            Interlocked.Increment(ref _invalidFrameCount);
            return;
        }

        switch (frame.Type)
        {
            case "click":
                if (string.IsNullOrWhiteSpace(frame.NodeId) || !target.Host.HandleClick(frame.NodeId))
                {
                    Interlocked.Increment(ref _invalidFrameCount);
                }
                break;
            case "change":
                if (string.IsNullOrWhiteSpace(frame.NodeId) ||
                    !target.Host.HandleChange(frame.NodeId, frame.Value))
                {
                    Interlocked.Increment(ref _invalidFrameCount);
                }
                break;
            case "windowClosed":
                target.Session.Close();
                break;
        }
    }

    private void Cleanup()
    {
        _running = false;
        var connection = Interlocked.Exchange(ref _activeConnection, null);
        connection?.Close(1000, "session ended");
        try
        {
            List<WindowEntry> windows;
            lock (_windowLock)
            {
                windows = [.. _windows];
            }

            foreach (var window in windows)
            {
                if (!window.Session.IsClosed)
                {
                    window.Session.Close();
                }
            }

            try
            {
                _acceptCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // 已释放
            }

            try
            {
                _listener?.Stop();
            }
            catch (SocketException)
            {
                // 监听已停止
            }

            _listener = null;
            _acceptCts?.Dispose();
            _acceptCts = null;
            _acceptTask = null;
        }
        finally
        {
            // 先停止接收新动作，再执行窗口关闭期间排入的清理动作。
            _uiQueue.CompleteAdding();
            while (_uiQueue.TryTake(out var pending))
            {
                try
                {
                    pending();
                }
                catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    Trace.WriteLine($"[Old8Lang Web GUI] UI 清理失败: {caughtException.Message}");
                }
            }

            _acceptingPosts = false;
            lock (_windowLock)
            {
                _windows.Clear();
            }

            _mainSession = null;
            _uiQueue.Dispose();
        }
    }

    private void TryOpenBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            _urlWriter.WriteLine(url);
            _urlWriter.Flush();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _acceptCts?.Cancel();
            _listener?.Stop();
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 释放阶段忽略底层套接字异常
        }
    }
}
