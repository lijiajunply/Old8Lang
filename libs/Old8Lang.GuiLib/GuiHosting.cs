namespace Old8Lang.GuiLib;

/// <summary>
/// 支持异步托管事件循环的 GUI 桌面（例如浏览器 WASM 宿主）。
/// 与同步 <see cref="IGuiDesktop.Run"/> 不同，它在等待会话结束时挂起而不是阻塞宿主线程。
/// </summary>
public interface IHostedGuiDesktop : IGuiDesktop
{
    /// <summary>
    /// 打开主窗口并异步等待全部窗口关闭；会话出错时由 <see cref="GuiApplication.RunHostedAsync"/> 重新抛出原始异常。
    /// </summary>
    Task RunHostedAsync(string title, GuiSession mainSession, CancellationToken cancellationToken);
}
