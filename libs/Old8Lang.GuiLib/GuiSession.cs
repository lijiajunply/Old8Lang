namespace Old8Lang.GuiLib;

/// <summary>
/// 桌面渲染宿主接口，由具体 UI 适配器实现。
/// </summary>
public interface IGuiRenderHost
{
    void Mount(GuiView view);
    void Update(GuiView view);
    void Close();
}

/// <summary>
/// 会话状态机：渲染调度、状态订阅、事件串行执行与错误收口，不依赖具体桌面实现。
/// </summary>
public sealed class GuiSession
{
    private readonly Func<GuiView> _body;
    private readonly Action<Action> _scheduler;
    private readonly Action<Action>? _post;
    private readonly HashSet<GuiState> _observedStates = [];
    private readonly Lock _gate = new();

    private HashSet<GuiState>? _observedThisRender;
    private IGuiRenderHost? _host;
    private bool _started;
    private bool _closed;
    private bool _rendering;
    private bool _inAction;
    private bool _dirty;
    private bool _refreshScheduled;
    private bool _mounted;
    private int _uiThreadId = -1;

    /// <param name="body">生成视图的回调。</param>
    /// <param name="scheduler">界面线程上安排刷新的方式；默认立即执行。</param>
    /// <param name="post">把操作转交给界面线程的方式；为空时不允许在后台线程写状态。</param>
    public GuiSession(Func<GuiView> body, Action<Action>? scheduler = null, Action<Action>? post = null)
    {
        _body = body ?? throw new ArgumentNullException(nameof(body));
        _scheduler = scheduler ?? (static action => action());
        _post = post;
    }

    /// <summary>会话关闭后触发一次；出错关闭时 <see cref="Error"/> 已经设置</summary>
    public event Action<GuiSession>? Closed;

    /// <summary>当前线程是否为会话所在的界面线程</summary>
    public bool IsOnUiThread => _uiThreadId == Environment.CurrentManagedThreadId;

    public bool IsClosed
    {
        get
        {
            lock (_gate)
            {
                return _closed;
            }
        }
    }

    public Exception? Error { get; private set; }

    public int RenderCount { get; private set; }

    public void AttachHost(IGuiRenderHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        lock (_gate)
        {
            _host = host;
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_closed || _started)
            {
                return;
            }

            _started = true;
            _uiThreadId = Environment.CurrentManagedThreadId;
        }

        RenderOnce(rethrow: true);
    }

    internal void Observe(GuiState state)
    {
        if (_observedThisRender?.Add(state) != true)
        {
            return;
        }

        // 在读取值之前就订阅：渲染期间后台线程写入的新值才不会漏掉刷新。
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _observedStates.Add(state);
        }

        state.AddObserver(this);
    }

    internal void NotifyStateChanged(GuiState state)
    {
        var scheduleNow = false;
        var postRefresh = false;
        var offThread = false;
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            if (_uiThreadId != -1 && Environment.CurrentManagedThreadId != _uiThreadId)
            {
                offThread = _post is null;
                if (!offThread)
                {
                    _dirty = true;
                    postRefresh = !_refreshScheduled;
                    _refreshScheduled = true;
                }
            }
            else
            {
                _dirty = true;
                scheduleNow = !_inAction;
            }
        }

        if (offThread)
        {
            var error = new GuiException("Gui: 禁止在后台线程写入状态或触发刷新");
            Fail(error);
            throw error;
        }

        if (postRefresh)
        {
            _post!(RunScheduledRefresh);
        }
        else if (scheduleNow)
        {
            ScheduleRefresh();
        }
    }

    /// <summary>
    /// 执行可能异步的语言回调。同步部分占用界面线程；之后界面可以继续响应，返回的任务在回调结束后完成且不会失败
    /// </summary>
    public Task DispatchAction(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var running = Task.CompletedTask;
        DispatchAction(() =>
        {
            var task = action();
            if (task.IsCompleted)
            {
                task.GetAwaiter().GetResult();
            }
            else
            {
                running = task;
            }
        });
        return running.IsCompleted ? Task.CompletedTask : ObserveAsync(running);
    }

    private async Task ObserveAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            if (_post is null)
            {
                FailOrWarn(ex);
            }
            else
            {
                _post(() => FailOrWarn(ex));
            }
        }
    }

    private void FailOrWarn(Exception exception)
    {
        if (IsClosed)
        {
            Console.Error.WriteLine($"警告: 窗口关闭后异步回调出错: {exception.Message}");
            return;
        }

        Fail(exception);
    }

    /// <summary>
    /// 串行执行一次语言回调；同一事件内的多次状态写入只提交一次刷新。
    /// </summary>
    public void DispatchAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            if (_inAction)
            {
                throw new GuiException("Gui: 不支持在回调中嵌套触发事件");
            }

            if (_uiThreadId != -1 && Environment.CurrentManagedThreadId != _uiThreadId)
            {
                throw new GuiException("Gui: 事件回调必须在 GUI 主线程执行，禁止后台线程直接操作状态和控件");
            }

            _inAction = true;
        }

        try
        {
            action();
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            Fail(ex);
        }
        finally
        {
            bool shouldSchedule;
            lock (_gate)
            {
                _inAction = false;
                shouldSchedule = _dirty && !_closed;
            }

            if (shouldSchedule && Error is null)
            {
                ScheduleRefresh();
            }
        }
    }

    public void Close()
    {
        IGuiRenderHost? host;
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            host = _host;
        }

        UnsubscribeAll();
        host?.Close();
        Closed?.Invoke(this);
    }

    /// <summary>
    /// 错误收口：停止接收事件、清理宿主并保留原始异常供 Run 边界重新抛出。
    /// </summary>
    public void Fail(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        IGuiRenderHost? host;
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            Error = exception;
            _closed = true;
            host = _host;
        }

        UnsubscribeAll();
        host?.Close();
        Closed?.Invoke(this);
    }

    private void ScheduleRefresh()
    {
        lock (_gate)
        {
            if (_closed || _refreshScheduled)
            {
                return;
            }

            _refreshScheduled = true;
        }

        _scheduler(RunScheduledRefresh);
    }

    private void RunScheduledRefresh()
    {
        lock (_gate)
        {
            _refreshScheduled = false;
            if (_closed)
            {
                return;
            }
        }

        RenderOnce(rethrow: false);
    }

    private void RenderOnce(bool rethrow)
    {
        lock (_gate)
        {
            if (_closed || _rendering)
            {
                return;
            }

            _rendering = true;
            _dirty = false;
        }

        try
        {
            var observedThisRender = new HashSet<GuiState>();
            _observedThisRender = observedThisRender;
            GuiView view;
            GuiState.PushRenderSession(this);
            try
            {
                view = _body();
            }
            finally
            {
                GuiState.PopRenderSession();
                _observedThisRender = null;
            }

            GuiViewValidator.Validate(view);
            CollectBoundStates(view, observedThisRender);
            SyncObservedStates(observedThisRender);
            RenderCount++;

            IGuiRenderHost? host;
            bool mounted;
            lock (_gate)
            {
                if (_closed)
                {
                    return;
                }

                host = _host;
                mounted = _mounted;
            }

            if (host is null)
            {
                return;
            }

            if (!mounted)
            {
                host.Mount(view);
                lock (_gate)
                {
                    _mounted = true;
                }
            }
            else
            {
                host.Update(view);
            }
        }
        catch (Exception ex)
        {
            Fail(ex);
            if (rethrow)
            {
                throw;
            }
        }
        finally
        {
            lock (_gate)
            {
                _rendering = false;
            }
        }
    }

    private void SyncObservedStates(HashSet<GuiState> current)
    {
        GuiState[] removed;
        GuiState[] added;
        lock (_gate)
        {
            removed = [.. _observedStates.Where(state => !current.Contains(state))];
            added = [.. current.Where(state => !_observedStates.Contains(state))];
            foreach (var state in removed)
            {
                _observedStates.Remove(state);
            }

            foreach (var state in added)
            {
                _observedStates.Add(state);
            }
        }

        foreach (var state in removed)
        {
            state.RemoveObserver(this);
        }

        foreach (var state in added)
        {
            state.AddObserver(this);
        }
    }

    /// <summary>
    /// 控件绑定的状态即使没有在 Body 中读取，也要订阅，否则程序写入后控件不会更新
    /// </summary>
    private static void CollectBoundStates(GuiView view, HashSet<GuiState> states)
    {
        if (view.ValueBinding is { } binding)
        {
            states.Add(binding.State);
        }

        foreach (var child in view.ChildViews)
        {
            CollectBoundStates(child, states);
        }
    }

    private void UnsubscribeAll()
    {
        GuiState[] states;
        lock (_gate)
        {
            states = [.. _observedStates];
            _observedStates.Clear();
        }

        foreach (var state in states)
        {
            state.RemoveObserver(this);
        }
    }
}
