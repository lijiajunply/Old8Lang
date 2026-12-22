using System.Diagnostics;
using Old8Lang.GuiLib;

namespace Old8Lang.Tests.Libraries.Gui;

[Trait("Category", "Performance")]
public class GuiPerformanceTests
{
    [Fact]
    public void Session_BackgroundStateWrite_FailsAndClosesHost()
    {
        var state = new GuiState(0);
        var scheduler = new ManualScheduler();
        var host = new RecordingHost();
        var session = new GuiSession(() => new TextGuiView("count=" + state.Get()), scheduler.Enqueue);
        session.AttachHost(host);
        session.Start();

        Exception? threadError = null;
        var thread = new Thread(() =>
        {
            try
            {
                state.Set(1);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                threadError = ex;
            }
        });
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));

        var error = Assert.IsType<GuiException>(threadError);
        Assert.Contains("后台线程", error.Message);
        Assert.Same(error, session.Error);
        Assert.True(session.IsClosed);
        Assert.Equal(1, host.CloseCount);
        Assert.Equal(0, scheduler.PendingCount);
    }

    [Fact]
    public void Session_BackgroundDispatchAction_IsRejectedWithoutRunningAction()
    {
        var host = new RecordingHost();
        var session = new GuiSession(() => new TextGuiView("x"));
        session.AttachHost(host);
        session.Start();

        Exception? threadError = null;
        var ran = false;
        var thread = new Thread(() =>
        {
            try
            {
                session.DispatchAction(() => ran = true);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                threadError = ex;
            }
        });
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));

        var error = Assert.IsType<GuiException>(threadError);
        Assert.Contains("GUI 主线程", error.Message);
        Assert.False(ran);
        Assert.False(session.IsClosed);
        Assert.Equal(0, host.CloseCount);
    }

    [Fact]
    public void Session_LargeBurstOfWrites_CoalescesIntoSingleRefresh()
    {
        var state = new GuiState(0);
        var scheduler = new ManualScheduler();
        var host = new RecordingHost();
        var session = new GuiSession(() => new TextGuiView("count=" + state.Get()), scheduler.Enqueue);
        session.AttachHost(host);
        session.Start();

        var stopwatch = Stopwatch.StartNew();
        for (var i = 1; i <= 10000; i++)
        {
            state.Set(i);
        }

        Assert.Equal(1, scheduler.PendingCount);
        scheduler.Drain();
        stopwatch.Stop();

        Assert.Equal(2, session.RenderCount);
        Assert.Equal(1, host.UpdateCount);
        Assert.Equal("count=10000", ((TextGuiView)host.LastView).Text);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10),
            $"合并写入耗时过长: {stopwatch.Elapsed}");
    }

    [Fact]
    public void Session_RepeatedActionRefreshes_StayWithinCoarseBudget()
    {
        var state = new GuiState(0);
        var fieldState = new GuiState("x");
        var host = new RecordingHost();
        var session = new GuiSession(() => new StackGuiView(GuiStackOrientation.Vertical,
        [
            new TextGuiView("count=" + state.Get()).Key("count").FontSize(20),
            new ButtonGuiView("加一", () => { }).Key("inc"),
            new TextFieldGuiView("hint", fieldState.Bind()).Key("field")
        ]));
        session.AttachHost(host);
        session.Start();

        const int iterations = 2000;
        var stopwatch = Stopwatch.StartNew();
        for (var i = 1; i <= iterations; i++)
        {
            session.DispatchAction(() => state.Set((int)state.Get() + 1));
        }

        stopwatch.Stop();

        Assert.Null(session.Error);
        Assert.Equal(iterations, state.Get());
        Assert.Equal(iterations + 1, session.RenderCount);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10),
            $"{iterations} 次刷新耗时过长: {stopwatch.Elapsed}");
    }

    [Fact]
    public void Reconciler_LargeKeyedReorder_StaysWithinCoarseBudget()
    {
        const int count = 5000;
        var oldViews = Enumerable.Range(0, count)
            .Select(i => new TextGuiView("old-" + i).Key("k" + i))
            .ToArray();
        var newViews = Enumerable.Range(0, count)
            .Select(i => new TextGuiView("new-" + (count - 1 - i)).Key("k" + (count - 1 - i)))
            .ToArray();

        var stopwatch = Stopwatch.StartNew();
        var matches = GuiChildReconciler.MatchOldIndices(oldViews, newViews);
        stopwatch.Stop();

        Assert.Equal(count, matches.Length);
        Assert.Equal(0, matches[^1]);
        Assert.Equal(count - 1, matches[0]);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5),
            $"大规模键复用匹配耗时过长: {stopwatch.Elapsed}");
    }

    private sealed class ManualScheduler
    {
        private readonly Queue<Action> _queue = new();

        public Action<Action> Enqueue => action => _queue.Enqueue(action);

        public int PendingCount => _queue.Count;

        public void Drain()
        {
            while (_queue.Count > 0)
            {
                _queue.Dequeue()();
            }
        }
    }

    private sealed class RecordingHost : IGuiRenderHost
    {
        public int MountCount { get; private set; }
        public int UpdateCount { get; private set; }
        public int CloseCount { get; private set; }
        public GuiView LastView { get; private set; } = null!;

        public void Mount(GuiView view)
        {
            MountCount++;
            LastView = view;
        }

        public void Update(GuiView view)
        {
            UpdateCount++;
            LastView = view;
        }

        public void Close() => CloseCount++;
    }
}
