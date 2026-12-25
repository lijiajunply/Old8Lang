using System.Collections.Concurrent;
using Old8Lang.GuiLib;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 无窗口 GUI 桌面替身：记录每帧视图，支持可配置的点击、输入与自定义步骤；
/// 未配置步骤时默认在挂载首帧后自动触发首个按钮一次，等它的动作结束后关闭会话，用于契约测试。
/// 转交给界面线程的操作进入队列，由 <see cref="WaitUntil"/> 或 <see cref="RunPending"/> 决定何时执行。
/// </summary>
public sealed class HeadlessGuiDesktop : IGuiDesktop
{
    private readonly BlockingCollection<Action> _posted = [];
    private readonly List<HeadlessWindow> _windows = [];
    private readonly List<Action<HeadlessGuiDesktop>> _steps = [];

    /// <summary>按打开顺序排列的窗口，第一个是主窗口</summary>
    public IReadOnlyList<HeadlessWindow> Windows => _windows;
    public HeadlessWindow Main => _windows[0];
    public string? LastTitle => _windows.LastOrDefault()?.Title;
    public GuiView? LastView => _windows.LastOrDefault()?.LastView;
    public int PendingCount => _posted.Count;

    /// <summary>正常执行完的步骤数</summary>
    public int CompletedSteps { get; private set; }

    /// <summary>步骤自身的异常，如断言失败。脚本或后端可能包装或捕获它，因此单独保留</summary>
    public Exception? StepError { get; private set; }

    public HeadlessWindow Window(string title) => _windows.Last(window => window.Title == title);

    public HeadlessGuiDesktop AddClick(string label)
    {
        _steps.Add(desktop => desktop.Main.Click(label));
        return this;
    }

    public HeadlessGuiDesktop AddInput(string value, string? keyId = null)
    {
        _steps.Add(desktop => desktop.Main.SetTextField(value, keyId));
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
        OpenWindow(title, session);
        if (_steps.Count == 0)
        {
            if (Main.ClickFirstButton() is { } action)
            {
                WaitUntil(() => action.IsCompleted);
            }
        }
        else
        {
            foreach (var step in _steps.TakeWhile(_ => !session.IsClosed))
            {
                try
                {
                    step(this);
                    CompletedSteps++;
                }
                catch (Exception error)
                {
                    StepError = error;
                    throw;
                }
            }
        }

        session.Close();
    }

    public void OpenWindow(string title, GuiSession session)
    {
        var window = new HeadlessWindow(title, session);
        _windows.Add(window);
        session.AttachHost(window);
        session.Start();
    }

    public void Post(Action action) => _posted.Add(action);

    /// <summary>执行已经排队的操作</summary>
    public void RunPending()
    {
        while (_posted.TryTake(out var action))
        {
            action();
        }
    }

    /// <summary>像事件循环一样执行排队的操作，直到条件成立</summary>
    public void WaitUntil(Func<bool> condition)
    {
        var deadline = System.Environment.TickCount64 + 30_000;
        RunPending();
        while (!condition())
        {
            if (System.Environment.TickCount64 > deadline)
            {
                throw new TimeoutException("等待界面状态超时");
            }

            if (_posted.TryTake(out var action, 10))
            {
                action();
            }
        }

        RunPending();
    }

    public static IReadOnlyList<string> CollectTexts(GuiView? view)
    {
        var list = new List<string>();
        CollectTextsInto(view, list);
        return list;
    }

    private static void CollectTextsInto(GuiView? view, List<string> list) =>
        list.AddRange(Descendants(view).OfType<TextGuiView>().Select(text => text.Text));

    /// <summary>按先序遍历整棵视图树</summary>
    private static IEnumerable<GuiView> Descendants(GuiView? view) =>
        view is null ? [] : view.ChildViews.SelectMany(Descendants).Prepend(view);

    /// <summary>一个窗口：记录每帧视图，并像真实按钮控件一样忽略执行期间的重复点击</summary>
    public sealed class HeadlessWindow(string title, GuiSession session) : IGuiRenderHost
    {
        private readonly List<GuiView> _frames = [];
        private readonly Dictionary<string, GuiButtonRunner> _runners = [];

        public string Title { get; } = title;
        public GuiSession Session { get; } = session;
        public GuiView? LastView => _frames.LastOrDefault();
        public IReadOnlyList<GuiView> Frames => _frames;
        public IReadOnlyList<string> Texts => CollectTexts(LastView);
        public int CloseCount { get; private set; }

        /// <summary>每帧渲染所在的线程</summary>
        public HashSet<int> RenderThreads { get; } = [];

        /// <returns>按钮动作的任务，动作完全结束后完成</returns>
        public Task Click(string label) =>
            Click(Descendants(LastView).OfType<ButtonGuiView>().FirstOrDefault(button => button.Label == label)
                  ?? throw new InvalidOperationException($"未找到按钮 {label}"));

        public Task? ClickFirstButton() =>
            Descendants(LastView).OfType<ButtonGuiView>().FirstOrDefault() is { } button ? Click(button) : null;

        private Task Click(ButtonGuiView button)
        {
            if (!_runners.TryGetValue(button.Label, out var runner))
            {
                _runners[button.Label] = runner = new GuiButtonRunner();
            }

            return runner.Click(Session, button);
        }

        public void SetTextField(string value, string? keyId = null)
        {
            var field = Descendants(LastView).OfType<TextFieldGuiView>()
                            .FirstOrDefault(field => keyId is null || field.KeyId == keyId)
                        ?? throw new InvalidOperationException(keyId is null ? "未找到输入框" : $"未找到 Key={keyId} 的输入框");
            field.Binding.Set(value);
        }

        public void Mount(GuiView view) => Update(view);

        public void Update(GuiView view)
        {
            RenderThreads.Add(System.Environment.CurrentManagedThreadId);
            _frames.Add(view);
        }

        public void Close() => CloseCount++;
    }
}
