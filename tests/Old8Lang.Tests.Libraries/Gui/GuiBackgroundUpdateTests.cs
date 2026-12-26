using System.Collections.Concurrent;
using Old8Lang.GuiLib;

namespace Old8Lang.Tests.Libraries.Gui;

/// <summary>后台线程写状态与异步动作：转交给界面线程的操作由测试决定何时执行</summary>
public class GuiBackgroundUpdateTests
{
    private readonly ConcurrentQueue<Action> _posted = [];

    [Fact]
    public void BackgroundWrites_AreVisibleImmediately_AndRefreshOnceOnUiThread()
    {
        var state = new GuiState(0);
        var threads = new List<int>();
        var session = Start(() =>
        {
            threads.Add(Environment.CurrentManagedThreadId);
            return new TextGuiView(state.Get().ToString()!);
        });

        OnBackground(() =>
        {
            state.Set(1);
            state.Set(2);
            Assert.Equal(2, state.Get());
        });

        Assert.Equal(1, session.RenderCount);
        Assert.Single(_posted);
        RunPosted();
        Assert.Equal([Environment.CurrentManagedThreadId, Environment.CurrentManagedThreadId], threads);
        Assert.Null(session.Error);
    }

    [Fact]
    public void BackgroundWriteDuringFirstRender_StillRefreshes()
    {
        var state = new GuiState("旧");
        var rendered = new List<object>();
        var session = Start(() =>
        {
            rendered.Add(state.Get());
            if (rendered.Count == 1)
            {
                OnBackground(() => state.Set("新"));
            }

            return new TextGuiView("x");
        });

        RunPosted();
        Assert.Equal(["旧", "新"], rendered);
        Assert.Null(session.Error);
    }

    [Fact]
    public void RefreshArrivingAfterClose_IsIgnored()
    {
        var state = new GuiState(0);
        var session = Start(() => new TextGuiView(state.Get().ToString()!));
        OnBackground(() => state.Set(1));
        session.Close();
        RunPosted();
        OnBackground(() => state.Set(2));

        Assert.Equal(1, session.RenderCount);
        Assert.Empty(_posted);
        Assert.Null(session.Error);
    }

    [Fact]
    public void AsyncActionError_ClosesSessionOnUiThread_ButIsIgnoredAfterClose()
    {
        foreach (var closeFirst in new[] { false, true })
        {
            var session = Start(() => new TextGuiView("x"));
            var pending = new TaskCompletionSource();
            var running = new GuiButtonRunner().Click(session, new ButtonGuiView("b", () => pending.Task));
            Assert.False(running.IsCompleted);
            if (closeFirst)
            {
                session.Close();
            }

            var failure = new InvalidOperationException("boom");
            pending.SetException(failure);
            Assert.True(SpinWait.SpinUntil(() => running.IsCompleted, TimeSpan.FromSeconds(30)));
            Assert.Equal(closeFirst, session.IsClosed);
            RunPosted();

            Assert.True(session.IsClosed);
            Assert.Same(closeFirst ? null : failure, session.Error);
        }
    }

    private GuiSession Start(Func<GuiView> body)
    {
        var session = new GuiSession(body, post: _posted.Enqueue);
        session.Start();
        return session;
    }

    private void RunPosted()
    {
        while (_posted.TryDequeue(out var action))
        {
            action();
        }
    }

    private static void OnBackground(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => error = Record.Exception(action));
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }
}
