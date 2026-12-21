using Old8Lang.GuiLib;

namespace Old8Lang.Tests.Libraries.Gui;

public class GuiLibTests
{
    [Fact]
    public void Modifiers_ReturnNewDescriptors_AndKeepOriginalsImmutable()
    {
        var text = new TextGuiView("明细");
        var sized = Assert.IsType<TextGuiView>(text.FontSize(24));
        var resized = Assert.IsType<TextGuiView>(sized.FontSize(30));
        var keyed = Assert.IsType<TextGuiView>(resized.Key("title"));

        Assert.NotSame(text, sized);
        Assert.Null(text.FontSizeValue);
        Assert.Equal(24, sized.FontSizeValue);
        Assert.Equal(30, resized.FontSizeValue);
        Assert.Null(resized.KeyId);
        Assert.Equal("title", keyed.KeyId);
        Assert.Equal(30, keyed.FontSizeValue);
        Assert.Equal("明细", keyed.Text);

        var stack = new StackGuiView(GuiStackOrientation.Vertical, [text]);
        var spaced = Assert.IsType<StackGuiView>(stack.Spacing(8));
        var padded = Assert.IsType<PaddingGuiView>(spaced.Padding(16));
        var paddedAgain = Assert.IsType<PaddingGuiView>(spaced.Padding(16));

        Assert.Null(stack.SpacingValue);
        Assert.Equal(8, spaced.SpacingValue);
        Assert.Same(spaced, padded.Child);
        Assert.Equal(16, padded.PaddingValue);
        Assert.NotSame(padded, paddedAgain);
        Assert.Same(spaced, paddedAgain.Child);
    }

    [Fact]
    public void Modifiers_RejectInvalidValues_WithFunctionAndArgumentInfo()
    {
        var text = new TextGuiView("a");
        var stack = new StackGuiView(GuiStackOrientation.Horizontal, []);

        AssertGuiError(() => text.FontSize(0), "FontSize", "第 1 个参数");
        AssertGuiError(() => text.FontSize(-1), "FontSize", "第 1 个参数");
        AssertGuiError(() => text.FontSize(double.NaN), "FontSize", "第 1 个参数");
        AssertGuiError(() => text.FontSize(double.PositiveInfinity), "FontSize", "第 1 个参数");
        AssertGuiError(() => stack.Spacing(-0.1), "Spacing", "第 1 个参数");
        AssertGuiError(() => stack.Spacing(double.NaN), "Spacing", "第 1 个参数");
        AssertGuiError(() => text.Padding(-1), "Padding", "第 1 个参数");
        AssertGuiError(() => text.Padding(double.PositiveInfinity), "Padding", "第 1 个参数");
        AssertGuiError(() => text.Key("  "), "Key", "第 1 个参数");
        AssertGuiError(() => text.Spacing(1), "Spacing");
        AssertGuiError(() => stack.FontSize(12), "FontSize");
    }

    [Fact]
    public void State_AcceptsOnlyFiniteScalars_AndKeepsKind()
    {
        AssertGuiError(() => new GuiState(null), "Gui.State", "第 1 个参数");
        AssertGuiError(() => new GuiState(new object()), "Gui.State", "第 1 个参数");
        AssertGuiError(() => new GuiState(double.NaN), "Gui.State", "第 1 个参数");
        AssertGuiError(() => new GuiState(double.NegativeInfinity), "Gui.State", "第 1 个参数");

        var state = new GuiState("hello");
        Assert.Equal(GuiValueKind.String, state.Kind);
        AssertGuiError(() => state.Set(1), "Gui.Set", "第 1 个参数");
        AssertGuiError(() => state.Set(true), "Gui.Set", "第 1 个参数");
        Assert.Equal("hello", state.Get());

        var number = new GuiState(1);
        number.Set(1.0);
        Assert.Equal(1, number.Get());
        Assert.Equal(2.5, SetAndRead(number, 2.5));
    }

    [Fact]
    public void Binding_OnlyWrapsStringState_AndRejectsNonStringWrites()
    {
        var number = new GuiState(1);
        AssertGuiError(() => number.Bind(), "Gui.Bind");

        var state = new GuiState("start");
        var binding = state.Bind();
        Assert.Equal("start", binding.Get());
        binding.Set("next");
        Assert.Equal("next", state.Get());
        Assert.Equal("next", binding.Get());
        AssertGuiError(() => binding.Set(123), "Gui.Binding.Set", "第 1 个参数");
        Assert.Equal("next", state.Get());
    }

    [Fact]
    public void Session_EqualStateWrite_DoesNotScheduleRefresh()
    {
        var state = new GuiState(0);
        var scheduler = new ManualScheduler();
        var host = new RecordingHost();
        var session = new GuiSession(() => new TextGuiView("count=" + state.Get()), scheduler.Enqueue);
        session.AttachHost(host);
        session.Start();

        state.Set(0);
        Assert.Equal(0, scheduler.PendingCount);
        Assert.Equal(1, session.RenderCount);

        state.Set(1);
        Assert.Equal(1, scheduler.PendingCount);
        scheduler.Drain();
        Assert.Equal(2, session.RenderCount);
        Assert.Equal(1, host.UpdateCount);
        Assert.Equal("count=1", Assert.IsType<TextGuiView>(host.LastView).Text);
    }

    [Fact]
    public void Session_CoalescesMultipleWritesInOneAction_IntoSingleRefresh()
    {
        var state = new GuiState(0);
        var scheduler = new ManualScheduler();
        var host = new RecordingHost();
        var session = new GuiSession(() => new TextGuiView("count=" + state.Get()), scheduler.Enqueue);
        session.AttachHost(host);
        session.Start();

        session.DispatchAction(() =>
        {
            state.Set(1);
            state.Set(2);
            state.Set(3);
        });

        Assert.Null(session.Error);
        Assert.Equal(1, scheduler.PendingCount);
        Assert.Equal(1, session.RenderCount);
        scheduler.Drain();
        Assert.Equal(2, session.RenderCount);
        Assert.Equal(1, host.UpdateCount);
        Assert.Equal("count=3", Assert.IsType<TextGuiView>(host.LastView).Text);
    }

    [Fact]
    public void Session_CoalescesMultipleExternalWrites_BeforeQueueDrains()
    {
        var state = new GuiState(0);
        var scheduler = new ManualScheduler();
        var host = new RecordingHost();
        var session = new GuiSession(() => new TextGuiView("count=" + state.Get()), scheduler.Enqueue);
        session.AttachHost(host);
        session.Start();

        state.Set(1);
        state.Set(2);
        state.Set(3);

        Assert.Equal(1, scheduler.PendingCount);
        scheduler.Drain();
        Assert.Equal(2, session.RenderCount);
        Assert.Equal(1, host.UpdateCount);
        Assert.Equal("count=3", Assert.IsType<TextGuiView>(host.LastView).Text);
    }

    [Fact]
    public void Session_ButtonAction_DispatchesOnceAndRefreshesAfterAction()
    {
        var state = new GuiState(0);
        var scheduler = new ManualScheduler();
        var host = new RecordingHost();
        Func<GuiView> body = () => new StackGuiView(GuiStackOrientation.Vertical,
        [
            new ButtonGuiView("加一", () => state.Set((int)state.Get() + 1)),
            new TextGuiView("count=" + state.Get())
        ]);
        var session = new GuiSession(body, scheduler.Enqueue);
        session.AttachHost(host);
        session.Start();

        var button = (ButtonGuiView)((StackGuiView)host.LastView).Children[0];
        session.DispatchAction(button.Action);

        Assert.Equal(1, state.Get());
        Assert.Equal(1, scheduler.PendingCount);
        scheduler.Drain();
        Assert.Equal(2, session.RenderCount);
        Assert.Equal("count=1", Assert.IsType<TextGuiView>(((StackGuiView)host.LastView).Children[1]).Text);
    }

    [Fact]
    public void Session_Unmount_UnbindsStateObservers()
    {
        var flag = new GuiState(true);
        var stateA = new GuiState(0);
        var stateB = new GuiState(10);
        var scheduler = new ManualScheduler();
        var host = new RecordingHost();
        Func<GuiView> body = () => new TextGuiView(flag.Get() is true
            ? "a=" + stateA.Get()
            : "b=" + stateB.Get());
        var session = new GuiSession(body, scheduler.Enqueue);
        session.AttachHost(host);
        session.Start();

        flag.Set(false);
        scheduler.Drain();
        Assert.Equal(2, session.RenderCount);

        scheduler.Reset();
        stateA.Set(99);
        Assert.Equal(0, scheduler.PendingCount);
        Assert.Equal(2, session.RenderCount);

        stateB.Set(20);
        Assert.Equal(1, scheduler.PendingCount);
        scheduler.Drain();
        Assert.Equal(3, session.RenderCount);
        Assert.Equal("b=20", Assert.IsType<TextGuiView>(host.LastView).Text);
    }

    [Fact]
    public void Session_TextFieldBinding_IsObservedAndSkipsEqualWrites()
    {
        var state = new GuiState("名字");
        var binding = state.Bind();
        var scheduler = new ManualScheduler();
        var host = new RecordingHost();
        var session = new GuiSession(() => new TextFieldGuiView("姓名", binding), scheduler.Enqueue);
        session.AttachHost(host);
        session.Start();

        binding.Set("名字");
        Assert.Equal(0, scheduler.PendingCount);

        binding.Set("新名字");
        Assert.Equal(1, scheduler.PendingCount);
        Assert.Equal("新名字", state.Get());
        scheduler.Drain();
        Assert.Equal(2, session.RenderCount);
        Assert.Equal(1, host.UpdateCount);
    }

    [Fact]
    public void Session_DuplicateSiblingKey_FailsBeforeUpdatingHost()
    {
        var state = new GuiState(0);
        var host = new RecordingHost();
        Func<GuiView> body = () => (int)state.Get() == 0
            ? new StackGuiView(GuiStackOrientation.Vertical,
            [
                new TextGuiView("a").Key("left"),
                new TextGuiView("b").Key("right")
            ])
            : new StackGuiView(GuiStackOrientation.Vertical,
            [
                new TextGuiView("a").Key("dup"),
                new TextGuiView("b").Key("dup")
            ]);
        var session = new GuiSession(body);
        session.AttachHost(host);
        session.Start();
        Assert.Equal(1, host.MountCount);

        session.DispatchAction(() => state.Set(1));

        Assert.True(session.IsClosed);
        var error = Assert.IsType<GuiException>(session.Error);
        Assert.Contains("Gui.Key", error.Message);
        Assert.Contains("dup", error.Message);
        Assert.Equal(0, host.UpdateCount);
        Assert.Equal(1, host.CloseCount);
    }

    [Fact]
    public void Session_RenderTimeStateCreateAndWrite_AreRejected()
    {
        var createSession = new GuiSession(() =>
        {
            _ = new GuiState(1);
            return new TextGuiView("x");
        });
        var createError = Assert.Throws<GuiException>(() => createSession.Start());
        Assert.Contains("Gui.State", createError.Message);
        Assert.Contains("渲染期间", createError.Message);

        var state = new GuiState(0);
        var writeSession = new GuiSession(() =>
        {
            state.Set(1);
            return new TextGuiView("x");
        });
        var writeError = Assert.Throws<GuiException>(() => writeSession.Start());
        Assert.Contains("Gui.Set", writeError.Message);
        Assert.Contains("渲染期间", writeError.Message);
        Assert.Equal(0, state.Get());
    }

    [Fact]
    public void Session_ActionError_StopsEventsClosesHostAndCleansObservers()
    {
        var state = new GuiState(0);
        var scheduler = new ManualScheduler();
        var host = new RecordingHost();
        var failure = new InvalidOperationException("callback boom");
        var session = new GuiSession(() => new TextGuiView("count=" + state.Get()), scheduler.Enqueue);
        session.AttachHost(host);
        session.Start();

        session.DispatchAction(() =>
        {
            state.Set(1);
            throw failure;
        });

        Assert.Same(failure, session.Error);
        Assert.True(session.IsClosed);
        Assert.Equal(1, host.CloseCount);
        Assert.Equal(0, scheduler.PendingCount);

        var laterActionRan = false;
        session.DispatchAction(() => laterActionRan = true);
        state.Set(2);
        Assert.False(laterActionRan);
        Assert.Equal(0, scheduler.PendingCount);
        Assert.Equal(1, session.RenderCount);
        Assert.Equal(0, host.UpdateCount);
    }

    [Fact]
    public void Session_RenderError_RethrowsAtBoundaryAndClosesHost()
    {
        var failure = new InvalidOperationException("render boom");
        var host = new RecordingHost();
        var session = new GuiSession(() => throw failure);
        session.AttachHost(host);

        var thrown = Assert.Throws<InvalidOperationException>(() => session.Start());

        Assert.Same(failure, thrown);
        Assert.Same(failure, session.Error);
        Assert.True(session.IsClosed);
        Assert.Equal(1, host.CloseCount);
        Assert.Equal(0, host.MountCount);
        Assert.Equal(0, session.RenderCount);
    }

    [Fact]
    public void Session_NestedAction_IsRejected()
    {
        var host = new RecordingHost();
        var session = new GuiSession(() => new TextGuiView("x"));
        session.AttachHost(host);
        session.Start();

        session.DispatchAction(() => session.DispatchAction(() => { }));

        Assert.True(session.IsClosed);
        var error = Assert.IsType<GuiException>(session.Error);
        Assert.Contains("嵌套", error.Message);
        Assert.Equal(1, host.CloseCount);
    }

    [Fact]
    public void Session_Close_IsIdempotentAndBlocksLaterRefreshes()
    {
        var state = new GuiState(0);
        var scheduler = new ManualScheduler();
        var host = new RecordingHost();
        var session = new GuiSession(() => new TextGuiView("count=" + state.Get()), scheduler.Enqueue);
        session.AttachHost(host);
        session.Start();

        state.Set(1);
        Assert.Equal(1, scheduler.PendingCount);
        session.Close();
        session.Close();

        Assert.True(session.IsClosed);
        Assert.Equal(1, host.CloseCount);
        scheduler.Drain();
        Assert.Equal(1, session.RenderCount);
        Assert.Equal(0, host.UpdateCount);

        state.Set(2);
        Assert.Equal(0, scheduler.PendingCount);
    }

    [Fact]
    public void Validator_RequiresViewRoot_AndRejectsInvalidTree()
    {
        AssertGuiError(() => GuiViewValidator.Validate(null), "Gui.Run", "必须返回一个 Gui 视图");
        GuiViewValidator.Validate(new TextGuiView("x").FontSize(12).Key("k"));
        AssertGuiError(() => GuiViewValidator.Validate(
            new StackGuiView(GuiStackOrientation.Vertical,
            [
                new TextGuiView("a").Key("same"),
                new TextGuiView("b").Key("same")
            ])), "Gui.Key", "same");
        GuiViewValidator.Validate(new StackGuiView(GuiStackOrientation.Vertical,
        [
            new StackGuiView(GuiStackOrientation.Horizontal, [new TextGuiView("a").Key("same")]),
            new TextGuiView("b").Key("same")
        ]));
    }

    [Fact]
    public void Reconciler_MatchesKeyedByKeyAndUnkeyedByPositionAndKind()
    {
        var oldViews = new GuiView[]
        {
            new TextGuiView("a").Key("first"),
            new TextGuiView("b"),
            new ButtonGuiView("ok", () => { }).Key("action")
        };
        var moved = new GuiView[]
        {
            new ButtonGuiView("new label", () => { }).Key("action"),
            new TextGuiView("c").Key("first")
        };
        Assert.Equal(new int?[] { 2, 0 }, GuiChildReconciler.MatchOldIndices(oldViews, moved));

        var unkeyedOld = new GuiView[]
        {
            new TextGuiView("a"),
            new ButtonGuiView("ok", () => { })
        };
        var unkeyedNew = new GuiView[]
        {
            new TextGuiView("a2"),
            new ButtonGuiView("ok2", () => { })
        };
        Assert.Equal(new int?[] { 0, 1 }, GuiChildReconciler.MatchOldIndices(unkeyedOld, unkeyedNew));

        var shiftedUnkeyed = new GuiView[]
        {
            new TextGuiView("b2"),
            new ButtonGuiView("ok2", () => { })
        };
        Assert.Equal(new int?[] { null, null }, GuiChildReconciler.MatchOldIndices(oldViews, shiftedUnkeyed));

        var kindChanged = new GuiView[]
        {
            new ButtonGuiView("replace", () => { }).Key("first")
        };
        Assert.Equal(new int?[] { null }, GuiChildReconciler.MatchOldIndices(oldViews, kindChanged));

        var empty = Array.Empty<GuiView>();
        Assert.Empty(GuiChildReconciler.MatchOldIndices(empty, empty));
        Assert.Equal(new int?[] { null }, GuiChildReconciler.MatchOldIndices(empty, [new TextGuiView("x")]));
        Assert.Empty(GuiChildReconciler.MatchOldIndices(oldViews, empty));
    }

    [Fact]
    public void Reconciler_RequiresSameStackOrientationForReuse()
    {
        var oldViews = new GuiView[] { new StackGuiView(GuiStackOrientation.Vertical, []).Key("stack") };
        var newViews = new GuiView[] { new StackGuiView(GuiStackOrientation.Horizontal, []).Key("stack") };
        Assert.Equal(new int?[] { null }, GuiChildReconciler.MatchOldIndices(oldViews, newViews));

        var sameOrientation = new GuiView[] { new StackGuiView(GuiStackOrientation.Vertical, []).Key("stack") };
        Assert.Equal(new int?[] { 0 }, GuiChildReconciler.MatchOldIndices(oldViews, sameOrientation));
    }

    private static void AssertGuiError(Action action, string? expectedPart, params string[] extraParts)
    {
        var error = Assert.Throws<GuiException>(action);
        if (expectedPart is not null)
        {
            Assert.Contains(expectedPart, error.Message);
        }

        foreach (var part in extraParts)
        {
            Assert.Contains(part, error.Message);
        }
    }

    private static object SetAndRead(GuiState state, object value)
    {
        state.Set(value);
        return state.Get();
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

        public void Reset() => _queue.Clear();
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
