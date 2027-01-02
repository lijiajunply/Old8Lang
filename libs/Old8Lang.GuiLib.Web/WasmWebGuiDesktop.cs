using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Old8Lang.GuiLib;

namespace Old8Lang.GuiLib.Web;

/// <summary>
/// 浏览器 WASM 托管桌面：通过 Worker 的 <c>postMessage</c> 发送 <see cref="GuiWebProtocol"/> v1 帧，
/// 主线程把用户交互以入站帧回传。与宿主的生命周期通过 <see cref="IHostedGuiDesktop"/> 异步等待。
/// </summary>
public sealed class WasmWebGuiDesktop : IHostedGuiDesktop
{
    private sealed class HostedWindow(WebRenderHost host, GuiSession session)
    {
        public WebRenderHost Host { get; } = host;
        public GuiSession Session { get; } = session;
    }

    private readonly Action<string> _sendFrame;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, HostedWindow> _windows = new(StringComparer.Ordinal);
    private readonly Dictionary<GuiSession, HostedWindow> _bySession = new();
    private bool _running;
    private int _nextWindowId;
    private int _invalidFrameCount;
    private System.Threading.ExecutionContext? _eventContext;

    /// <summary>创建 WASM 托管桌面。</summary>
    /// <param name="sendFrame">把出站协议帧 JSON 发送到主线程的回调。</param>
    public WasmWebGuiDesktop(Action<string> sendFrame)
    {
        _sendFrame = sendFrame ?? throw new ArgumentNullException(nameof(sendFrame));
    }

    /// <summary>被忽略的畸形/未知目标入站帧数量（诊断用）。</summary>
    public int InvalidFrameCount
    {
        get
        {
            lock (_gate)
            {
                return _invalidFrameCount;
            }
        }
    }

    /// <summary>当前是否有托管会话在运行。</summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _running;
            }
        }
    }

    /// <inheritdoc />
    public void Run(string title, GuiSession session) =>
        throw new GuiException("Gui.Run: WASM 托管桌面只能通过真异步挂起路径运行");

    /// <inheritdoc />
    public async Task RunHostedAsync(string title, GuiSession mainSession, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(mainSession);

        lock (_gate)
        {
            if (_running)
            {
                throw new GuiException("Gui.Run: 不支持嵌套 Run，也不支持在同一 WASM 桌面实例上并行运行");
            }

            _running = true;
            _windows.Clear();
            _bySession.Clear();
            _nextWindowId = 0;
            _invalidFrameCount = 0;
            // 捕获 VM 执行上下文（输出重定向、错误作用域、原生调用上下文等），
            // 后续从 JS 事件回调派发交互时在相同 AsyncLocal 环境中执行。
            _eventContext = System.Threading.ExecutionContext.Capture();
        }

        try
        {
            _ = CreateWindow(title, mainSession);
            try
            {
                mainSession.Start();
            }
            catch
            {
                RemoveWindow(mainSession);
                throw;
            }

            if (mainSession.Error is not null)
            {
                ExceptionDispatchInfo.Capture(mainSession.Error).Throw();
            }

            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnClosed(GuiSession _) => closed.TrySetResult();
            mainSession.Closed += OnClosed;
            if (mainSession.IsClosed)
            {
                closed.TrySetResult();
            }

            try
            {
                if (cancellationToken.CanBeCanceled)
                {
                    await closed.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await closed.Task.ConfigureAwait(false);
                }
            }
            finally
            {
                mainSession.Closed -= OnClosed;
            }
        }
        finally
        {
            lock (_gate)
            {
                _running = false;
                _eventContext = null;
            }
        }
    }

    /// <inheritdoc />
    public void OpenWindow(string title, GuiSession session)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(session);
        lock (_gate)
        {
            if (!_running)
            {
                throw new GuiException("Gui.OpenWindow: 只能在 Gui.Run 运行期间调用");
            }
        }

        _ = CreateWindow(title, session);
        session.Start();
        if (session.Error is not null)
        {
            ExceptionDispatchInfo.Capture(session.Error).Throw();
        }
    }

    /// <inheritdoc />
    public void Post(Action action)
    {
        if (action is null)
        {
            return;
        }

        try
        {
            System.Threading.ExecutionContext? context;
            lock (_gate)
            {
                if (!_running) return;
                context = _eventContext;
            }

            if (context is null)
            {
                action();
            }
            else
            {
                System.Threading.ExecutionContext.Run(context, _ => action(), null);
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            Trace.WriteLine($"[Old8Lang WASM GUI] UI 操作失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 接收主线程转发的入站协议帧并派发到对应窗口。畸形帧或未知目标会被忽略。
    /// </summary>
    /// <returns>帧有效且已处理时返回 true。</returns>
    public bool DeliverEvent(string json)
    {
        System.Threading.ExecutionContext? context;
        lock (_gate)
        {
            context = _eventContext;
        }

        if (context is null)
        {
            return DeliverEventCore(json);
        }

        var delivered = false;
        System.Threading.ExecutionContext.Run(context, _ => delivered = DeliverEventCore(json), null);
        return delivered;
    }

    private bool DeliverEventCore(string json)
    {
        if (!GuiWebProtocol.TryDeserializeInbound(json, out var message) || message is null)
        {
            MarkInvalid();
            return false;
        }

        HostedWindow? target;
        lock (_gate)
        {
            if (!_windows.TryGetValue(message.WindowId!, out target))
            {
                target = null;
            }
        }

        if (target is null)
        {
            MarkInvalid();
            return false;
        }

        switch (message.Type)
        {
            case "click":
                if (string.IsNullOrWhiteSpace(message.NodeId) || !target.Host.HandleClick(message.NodeId!))
                {
                    MarkInvalid();
                    return false;
                }

                return true;
            case "change":
                if (string.IsNullOrWhiteSpace(message.NodeId) ||
                    !target.Host.HandleChange(message.NodeId!, message.Value))
                {
                    MarkInvalid();
                    return false;
                }

                return true;
            case "windowClosed":
                target.Session.Close();
                return true;
            default:
                MarkInvalid();
                return false;
        }
    }

    private HostedWindow CreateWindow(string title, GuiSession session)
    {
        string id;
        lock (_gate)
        {
            id = $"w{++_nextWindowId}";
        }

        var host = new WebRenderHost(id, session, SendFrame) { Title = title };
        var entry = new HostedWindow(host, session);
        lock (_gate)
        {
            _windows[id] = entry;
            _bySession[session] = entry;
        }

        session.AttachHost(host);
        session.Closed += _ => OnSessionClosed(entry);
        return entry;
    }

    private void SendFrame(GuiOutboundMessage frame) =>
        _sendFrame(GuiWebProtocol.SerializeOutbound(frame));

    private void OnSessionClosed(HostedWindow entry)
    {
        RemoveWindow(entry.Session);
        if (entry.Session.Error is { } error)
        {
            SendFrame(GuiWebProtocol.Error(entry.Host.WindowId, error.Message));
        }
    }

    private void RemoveWindow(GuiSession session)
    {
        lock (_gate)
        {
            if (_bySession.Remove(session, out var entry))
            {
                _windows.Remove(entry.Host.WindowId);
            }
        }
    }

    private void MarkInvalid()
    {
        lock (_gate)
        {
            _invalidFrameCount++;
        }
    }
}
