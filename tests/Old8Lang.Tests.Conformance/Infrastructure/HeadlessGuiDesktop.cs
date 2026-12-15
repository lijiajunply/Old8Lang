using Old8Lang.GuiLib;

namespace Old8Lang.Tests.TestInfrastructure;

/// <summary>
/// 无窗口 GUI 桌面替身：挂载首帧后自动触发首个按钮一次并关闭会话，用于契约测试。
/// </summary>
public sealed class HeadlessGuiDesktop : IGuiDesktop
{
    private readonly RecordingGuiHost _host = new();

    public string? LastTitle { get; private set; }
    public GuiSession? LastSession { get; private set; }
    public GuiView? LastView => _host.LastView;

    public void Run(string title, GuiSession session)
    {
        LastTitle = title;
        LastSession = session;
        session.AttachHost(_host);
        session.Start();
        if (session.Error is null && !session.IsClosed)
        {
            var button = FindFirstButton(_host.LastView);
            if (button is not null)
            {
                session.DispatchAction(button.Action);
            }
        }

        session.Close();
    }

    private static ButtonGuiView? FindFirstButton(GuiView? view) => view switch
    {
        ButtonGuiView button => button,
        StackGuiView stack => stack.Children.Select(FindFirstButton).FirstOrDefault(b => b is not null),
        PaddingGuiView padding => FindFirstButton(padding.Child),
        _ => null
    };

    private sealed class RecordingGuiHost : IGuiRenderHost
    {
        public GuiView? LastView { get; private set; }

        public void Mount(GuiView view) => LastView = view;

        public void Update(GuiView view) => LastView = view;

        public void Close()
        {
        }
    }
}
