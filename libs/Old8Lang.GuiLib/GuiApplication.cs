using System.Runtime.CompilerServices;

namespace Old8Lang.GuiLib;

/// <summary>
/// 一次 <c>Gui.Run</c>：管理主窗口与其他窗口。主窗口关闭或任一窗口出错时关闭全部窗口
/// </summary>
public sealed class GuiApplication
{
    private static readonly ConditionalWeakTable<IGuiDesktop, GuiApplication> Running = new();

    private readonly IGuiDesktop _desktop;
    private readonly GuiSession _main;
    private readonly HashSet<GuiSession> _sessions = [];
    private readonly Lock _gate = new();
    private Exception? _error;
    private bool _closing;

    private GuiApplication(IGuiDesktop desktop, Func<GuiView> body)
    {
        _desktop = desktop;
        _main = CreateSession(body);
    }

    /// <summary>
    /// 打开主窗口并运行到全部窗口关闭；任一窗口出错时抛出最先发生的原始错误
    /// </summary>
    public static void Run(IGuiDesktop desktop, string title, Func<GuiView> body)
    {
        var application = new GuiApplication(desktop, body);
        if (!Running.TryAdd(desktop, application))
        {
            throw new GuiException("Gui.Run: 不支持嵌套 Run");
        }

        try
        {
            desktop.Run(title, application._main);
        }
        finally
        {
            application.CloseAll();
            Running.Remove(desktop);
        }

        if (application._error is { } error)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    /// <summary>
    /// 在异步宿主（如浏览器 WASM）中打开主窗口并等待会话结束。
    /// 复用与同步 <see cref="Run"/> 完全一致的运行表、会话生命周期与首错重抛逻辑。
    /// </summary>
    public static async Task RunHostedAsync(IHostedGuiDesktop desktop, string title, Func<GuiView> body,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(desktop);
        var application = new GuiApplication(desktop, body);
        if (!Running.TryAdd(desktop, application))
        {
            throw new GuiException("Gui.Run: 不支持嵌套 Run");
        }

        try
        {
            await desktop.RunHostedAsync(title, application._main, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            application.CloseAll();
            Running.Remove(desktop);
        }

        if (application._error is { } error)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    /// <summary>
    /// 打开另一个窗口。从后台线程调用时立即返回，实际打开转到界面线程
    /// </summary>
    public static GuiWindow OpenWindow(IGuiDesktop desktop, string title, Func<GuiView> body)
    {
        if (GuiState.IsRendering)
        {
            throw new GuiException("Gui.OpenWindow: 禁止在渲染期间打开窗口");
        }

        if (!Running.TryGetValue(desktop, out var application) || application._main.IsClosed)
        {
            throw new GuiException("Gui.OpenWindow: 只能在 Gui.Run 运行期间调用");
        }

        var session = application.CreateSession(body);
        application.OnUiThread(() => application.Show(title, session));
        return new GuiWindow(application, session);
    }

    internal void CloseWindow(GuiSession session) => OnUiThread(session.Close);

    private void OnUiThread(Action action)
    {
        if (_main.IsOnUiThread)
        {
            action();
        }
        else
        {
            _desktop.Post(action);
        }
    }

    private void Show(string title, GuiSession session)
    {
        // 排队期间可能已经关闭，或主窗口已经退出。
        if (session.IsClosed)
        {
            return;
        }

        try
        {
            _desktop.OpenWindow(title, session);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 首次渲染的错误已由会话记录；桌面自身的失败在这里补记。
            session.Fail(ex);
        }
    }

    private GuiSession CreateSession(Func<GuiView> body)
    {
        var session = new GuiSession(body, post: _desktop.Post);
        session.Closed += OnSessionClosed;
        bool closing;
        lock (_gate)
        {
            closing = _closing;
            _sessions.Add(session);
        }

        // 后台线程可能在主窗口关闭的同时打开窗口。
        if (closing)
        {
            session.Close();
        }

        return session;
    }

    private void OnSessionClosed(GuiSession session)
    {
        lock (_gate)
        {
            _sessions.Remove(session);
            _error ??= session.Error;
        }

        if (session.Error is not null || ReferenceEquals(session, _main))
        {
            CloseAll();
        }
    }

    private void CloseAll()
    {
        GuiSession[] remaining;
        lock (_gate)
        {
            if (_closing)
            {
                return;
            }

            _closing = true;
            remaining = [.. _sessions];
        }

        foreach (var session in remaining)
        {
            session.Close();
        }
    }
}

/// <summary>
/// 由 <c>Gui.OpenWindow</c> 打开的窗口
/// </summary>
public sealed class GuiWindow
{
    private readonly GuiApplication _application;
    private readonly GuiSession _session;

    internal GuiWindow(GuiApplication application, GuiSession session)
    {
        _application = application;
        _session = session;
    }

    /// <summary>窗口是否仍然打开；从后台线程打开时，实际显示之前也为 <c>true</c></summary>
    public bool IsOpen => !_session.IsClosed;

    /// <summary>关闭窗口；可以重复调用，也可以在后台线程调用</summary>
    public void Close() => _application.CloseWindow(_session);
}
