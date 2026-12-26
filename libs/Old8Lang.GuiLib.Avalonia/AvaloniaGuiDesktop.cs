using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace Old8Lang.GuiLib.Avalonia;

public sealed class GuiAvaloniaApplication : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
    }
}

/// <summary>
/// Avalonia 桌面入口：仅在 Run 时初始化图形平台，并保证一个进程只启动一次。
/// </summary>
public sealed class AvaloniaGuiDesktop : IGuiDesktop
{
    private static readonly int MainThreadId = Environment.CurrentManagedThreadId;
    private static int _started;

    public void Run(string title, GuiSession session)
    {
        if (Environment.CurrentManagedThreadId != MainThreadId)
        {
            throw new GuiException("Gui.Run: 必须在进程主线程调用，首版不支持后台线程直接启动 GUI");
        }

        if (Application.Current is not null)
        {
            throw new GuiException("Gui.Run: 当前进程已存在桌面应用或事件循环，无法再次启动 GUI");
        }

        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new GuiException("Gui.Run: 不支持嵌套 Run，也不支持在同一进程内第二次启动 GUI");
        }

        ClassicDesktopStyleApplicationLifetime? lifetime;
        Window? window = null;
        try
        {
            lifetime = new ClassicDesktopStyleApplicationLifetime
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown,
                Args = []
            };

            var builder = AppBuilder.Configure<GuiAvaloniaApplication>()
                .UsePlatformDetect()
                .WithInterFont();
            builder.SetupWithLifetime(lifetime);

            // 主窗口的会话关闭后结束事件循环；其他窗口只关闭自己。
            session.Closed += _ => Dispatcher.UIThread.Post(() => lifetime.Shutdown());
            window = CreateWindow(title, session);
            session.Start();
            if (session.Error is not null)
            {
                return;
            }

            lifetime.MainWindow = window;
            window.Show();
            lifetime.Start();
        }
        finally
        {
            try
            {
                window?.Close();
            }
            catch (Exception caughtException) when (caughtException is ObjectDisposedException or AggregateException or InvalidOperationException or IOException or System.Net.Sockets.SocketException or OperationCanceledException) {
                // 窗口已在平台层销毁时忽略
            }
        }

        if (session.Error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(session.Error).Throw();
        }
    }

    public void OpenWindow(string title, GuiSession session)
    {
        var window = CreateWindow(title, session);
        session.Start();
        if (!session.IsClosed)
        {
            window.Show();
        }
    }

    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    private static Window CreateWindow(string title, GuiSession session)
    {
        var window = new Window
        {
            Title = title,
            Width = 560,
            Height = 420,
            MinWidth = 240,
            MinHeight = 160
        };
        session.AttachHost(new AvaloniaRenderHost(window, session));
        window.Closing += (_, _) => session.Close();
        return window;
    }
}
