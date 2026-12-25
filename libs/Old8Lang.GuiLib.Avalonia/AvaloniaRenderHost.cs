using Avalonia.Controls;
using Avalonia.Threading;
using Old8Lang.GuiLib.Avalonia.Controls;

namespace Old8Lang.GuiLib.Avalonia;

/// <summary>
/// 将不可变视图描述树映射为 Avalonia 控件，并按父节点、种类、Key 或同级位置复用。
/// </summary>
internal sealed class AvaloniaRenderHost : IGuiRenderHost
{
    private readonly Window _window;
    private readonly GuiSession _session;
    private GuiNode? _root;
    private bool _closing;

    public AvaloniaRenderHost(Window window, GuiSession session)
    {
        _window = window;
        _session = session;
    }

    public void Mount(GuiView view)
    {
        _root = GuiNode.Create(view, _session);
        _window.Content = _root.Control;
    }

    public void Update(GuiView view)
    {
        if (_root is null)
        {
            Mount(view);
            return;
        }

        if (_root.Kind != GuiChildReconciler.GetKind(view))
        {
            _root.Dispose();
            Mount(view);
            return;
        }

        _root.Update(view);
    }

    public void Close()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        _root?.Dispose();
        _root = null;

        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _window.Close();
            }
            catch (Exception caughtException) when (caughtException is ObjectDisposedException or AggregateException or InvalidOperationException or IOException or System.Net.Sockets.SocketException or OperationCanceledException) {
                // 窗口可能尚未显示或已关闭
            }
        });
    }
}
