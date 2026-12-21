using Old8Lang.GuiLib;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 无窗口 GUI 桌面替身：记录每帧视图，支持可配置的点击、输入与自定义步骤；
/// 未配置步骤时默认在挂载首帧后自动触发首个按钮一次并关闭会话，用于契约测试。
/// </summary>
public sealed class HeadlessGuiDesktop : IGuiDesktop
{
    private readonly RecordingGuiHost _host = new();
    private readonly List<Action<HeadlessGuiDesktop>> _steps = [];

    public string? LastTitle { get; private set; }
    public GuiSession? LastSession { get; private set; }
    public GuiView? LastView => _host.LastView;
    public IReadOnlyList<GuiView> Frames => _host.Frames;
    public int MountCount => _host.MountCount;
    public int UpdateCount => _host.UpdateCount;
    public int CloseCount => _host.CloseCount;
    public bool AutoClose { get; set; } = true;

    public HeadlessGuiDesktop AddClick(string label)
    {
        _steps.Add(desktop => desktop.ClickButton(label));
        return this;
    }

    public HeadlessGuiDesktop AddInput(string value, string? keyId = null)
    {
        _steps.Add(desktop => desktop.SetTextField(value, keyId));
        return this;
    }

    public HeadlessGuiDesktop AddStep(Action<HeadlessGuiDesktop> step)
    {
        ArgumentNullException.ThrowIfNull(step);
        _steps.Add(step);
        return this;
    }

    public void Run(string title, GuiSession session)
    {
        LastTitle = title;
        LastSession = session;
        session.AttachHost(_host);
        session.Start();

        if (session.Error is null && !session.IsClosed)
        {
            if (_steps.Count == 0)
            {
                var button = FindFirstButton(_host.LastView);
                if (button is not null)
                {
                    session.DispatchAction(button.Action);
                }
            }
            else
            {
                foreach (var step in _steps)
                {
                    if (session.Error is not null || session.IsClosed)
                    {
                        break;
                    }

                    step(this);
                }
            }
        }

        if (AutoClose)
        {
            session.Close();
        }
    }

    public void ClickButton(string label)
    {
        var button = FindButton(_host.LastView, label)
            ?? throw new InvalidOperationException($"未找到按钮 {label}");
        LastSession!.DispatchAction(button.Action);
    }

    public void SetTextField(string value, string? keyId = null)
    {
        var field = FindTextField(_host.LastView, keyId)
            ?? throw new InvalidOperationException(keyId is null ? "未找到输入框" : $"未找到 Key={keyId} 的输入框");
        field.Binding.Set(value);
    }

    public static IReadOnlyList<string> CollectTexts(GuiView? view)
    {
        var list = new List<string>();
        CollectTextsInto(view, list);
        return list;
    }

    private static void CollectTextsInto(GuiView? view, List<string> list)
    {
        switch (view)
        {
            case TextGuiView text:
                list.Add(text.Text);
                break;
            case StackGuiView stack:
                foreach (var child in stack.Children)
                {
                    CollectTextsInto(child, list);
                }

                break;
            case PaddingGuiView padding:
                CollectTextsInto(padding.Child, list);
                break;
        }
    }

    private static ButtonGuiView? FindFirstButton(GuiView? view) => view switch
    {
        ButtonGuiView button => button,
        StackGuiView stack => stack.Children.Select(FindFirstButton).FirstOrDefault(b => b is not null),
        PaddingGuiView padding => FindFirstButton(padding.Child),
        _ => null
    };

    private static ButtonGuiView? FindButton(GuiView? view, string label) => view switch
    {
        ButtonGuiView button when button.Label == label => button,
        StackGuiView stack => stack.Children.Select(child => FindButton(child, label)).FirstOrDefault(b => b is not null),
        PaddingGuiView padding => FindButton(padding.Child, label),
        _ => null
    };

    private static TextFieldGuiView? FindTextField(GuiView? view, string? keyId) => view switch
    {
        TextFieldGuiView field when keyId is null || field.KeyId == keyId => field,
        StackGuiView stack => stack.Children.Select(child => FindTextField(child, keyId)).FirstOrDefault(f => f is not null),
        PaddingGuiView padding => FindTextField(padding.Child, keyId),
        _ => null
    };

    private sealed class RecordingGuiHost : IGuiRenderHost
    {
        private readonly List<GuiView> _frames = [];

        public GuiView? LastView { get; private set; }
        public IReadOnlyList<GuiView> Frames => _frames;
        public int MountCount { get; private set; }
        public int UpdateCount { get; private set; }
        public int CloseCount { get; private set; }

        public void Mount(GuiView view)
        {
            MountCount++;
            LastView = view;
            _frames.Add(view);
        }

        public void Update(GuiView view)
        {
            UpdateCount++;
            LastView = view;
            _frames.Add(view);
        }

        public void Close()
        {
            CloseCount++;
        }
    }
}
