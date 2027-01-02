using System.Text.Json;
using Old8Lang.GuiLib;
using Old8Lang.GuiLib.Web;

namespace Old8Lang.Tests.Libraries.Gui;

public class WebRenderHostTests
{
    [Fact]
    public void Reconcile_ReusesNodeIdsByKeyAndKind_AndRemovesOldRoutes()
    {
        var frames = new List<GuiOutboundMessage>();
        var variant = 0;
        var tick = new GuiState(0);
        Func<GuiView> body = () =>
        {
            _ = tick.Get();
            return variant switch
            {
                0 => new StackGuiView(GuiStackOrientation.Vertical,
                [
                    new ButtonGuiView("A", () => { }).Key("a"),
                    new ButtonGuiView("B", () => { }).Key("b")
                ]),
                1 => new StackGuiView(GuiStackOrientation.Vertical,
                [
                    new ButtonGuiView("B2", () => { }).Key("b"),
                    new TextGuiView("新").Key("c"),
                    new ButtonGuiView("A2", () => { }).Key("a")
                ]),
                2 => new StackGuiView(GuiStackOrientation.Vertical,
                [
                    new ButtonGuiView("A3", () => { }).Key("a")
                ]),
                _ => new StackGuiView(GuiStackOrientation.Vertical,
                [
                    new TextGuiView("同键换类型").Key("a")
                ])
            };
        };
        var session = new GuiSession(body, post: action => action());
        var host = new WebRenderHost("w1", session, message => { lock (frames) frames.Add(message); });
        session.AttachHost(host);
        session.Start();
        var mount = Assert.Single(frames);
        var rootId = mount.Root!.NodeId;
        var idA = mount.Root.Children![0].NodeId;
        var idB = mount.Root.Children[1].NodeId;
        Assert.NotEqual(idA, idB);

        variant = 1;
        tick.Set(1);
        var update1 = frames.Last();
        Assert.Equal("update", update1.Type);
        Assert.Equal(rootId, update1.Root!.NodeId);
        Assert.Equal(idB, update1.Root.Children![0].NodeId);
        var idC = update1.Root.Children[1].NodeId;
        Assert.NotEqual(idA, idC);
        Assert.NotEqual(idB, idC);
        Assert.Equal(idA, update1.Root.Children[2].NodeId);
        Assert.NotEqual(idA, idB);
        Assert.NotNull(host.CreateMountSnapshot().Root);

        variant = 2;
        tick.Set(2);
        var update2 = frames.Last();
        var update2Children = update2.Root!.Children!;
        Assert.Single(update2Children);
        Assert.Equal(idA, update2Children[0].NodeId);
        Assert.False(host.HandleClick(idB)); // 已移除的旧节点不再路由
        Assert.True(host.HandleClick(idA));

        variant = 3;
        tick.Set(3);
        var update3 = frames.Last();
        Assert.Equal("text", update3.Root!.Children![0].Kind);
        Assert.NotEqual(idA, update3.Root.Children[0].NodeId);
        Assert.False(host.HandleClick(idA));
    }

    [Fact]
    public void AsyncButton_IgnoresReentrantClick_AndEmitsBusyFrames()
    {
        var gateLock = new Lock();
        var gates = new Queue<TaskCompletionSource>();
        var calls = 0;
        var frames = new List<GuiOutboundMessage>();
        var button = new ButtonGuiView("异步", async () =>
        {
            Interlocked.Increment(ref calls);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (gateLock)
            {
                gates.Enqueue(gate);
            }

            await gate.Task.ConfigureAwait(false);
        });
        var session = new GuiSession(() => new StackGuiView(GuiStackOrientation.Vertical, [button]),
            post: action => action());
        var host = new WebRenderHost("w1", session, message => { lock (frames) frames.Add(message); });
        session.AttachHost(host);
        session.Start();
        var nodeId = Assert.Single(frames).Root!.Children![0].NodeId;

        Assert.True(host.HandleClick(nodeId));
        Assert.True(host.HandleClick(nodeId)); // 运行中重入被忽略
        Assert.Equal(1, Volatile.Read(ref calls));
        Assert.Single(BusyFrames(frames, nodeId, true));

        lock (gateLock)
        {
            gates.Dequeue().SetResult();
        }

        SpinWait.SpinUntil(() => BusyFrames(frames, nodeId, false).Count == 1, TimeSpan.FromSeconds(5));
        Assert.Single(BusyFrames(frames, nodeId, false));

        Assert.True(host.HandleClick(nodeId));
        Assert.Equal(2, Volatile.Read(ref calls));
        SpinWait.SpinUntil(() => BusyFrames(frames, nodeId, true).Count == 2, TimeSpan.FromSeconds(5));
        lock (gateLock)
        {
            gates.Dequeue().SetResult();
        }

        SpinWait.SpinUntil(() => BusyFrames(frames, nodeId, false).Count == 2, TimeSpan.FromSeconds(5));
        Assert.Equal(2, BusyFrames(frames, nodeId, false).Count);
    }

    private static List<GuiOutboundMessage> BusyFrames(List<GuiOutboundMessage> frames, string nodeId, bool busy)
    {
        lock (frames)
        {
            return [.. frames.Where(frame => frame.Type == "busy" && frame.NodeId == nodeId && frame.Busy == busy)];
        }
    }

    [Fact]
    public void ChangeEvents_ValidateTypeAndUpdateBindings()
    {
        var text = new GuiState("");
        var check = new GuiState(false);
        var select = new GuiState("a");
        var slider = new GuiState(0.5);
        var frames = new List<GuiOutboundMessage>();
        var body = new StackGuiView(GuiStackOrientation.Vertical,
        [
            new TextFieldGuiView("提示", text.Bind()),
            new CheckboxGuiView("勾", check.Bind()),
            new SelectGuiView(["a", "b"], select.Bind()),
            new SliderGuiView(0, 1, slider.Bind())
        ]);
        var session = new GuiSession(() => body, post: action => action());
        var host = new WebRenderHost("w1", session, message => { lock (frames) frames.Add(message); });
        session.AttachHost(host);
        session.Start();
        var root = frames[0].Root!;
        string[] ids = [.. root.Children!.Select(child => child.NodeId)];

        Assert.True(host.HandleChange(ids[0], JsonDocument.Parse("\"hello\"").RootElement));
        Assert.Equal("hello", text.Get());
        Assert.False(host.HandleChange(ids[0], JsonDocument.Parse("123").RootElement));
        Assert.Equal("hello", text.Get());

        Assert.True(host.HandleChange(ids[1], JsonDocument.Parse("true").RootElement));
        Assert.Equal(true, check.Get());
        Assert.False(host.HandleChange(ids[1], JsonDocument.Parse("\"true\"").RootElement));

        Assert.True(host.HandleChange(ids[2], JsonDocument.Parse("\"b\"").RootElement));
        Assert.Equal("b", select.Get());
        Assert.False(host.HandleChange(ids[2], JsonDocument.Parse("\"missing\"").RootElement));
        Assert.Equal("b", select.Get());

        Assert.True(host.HandleChange(ids[3], JsonDocument.Parse("0.75").RootElement));
        Assert.Equal(0.75, slider.Get());
        Assert.False(host.HandleChange(ids[3], JsonDocument.Parse("\"x\"").RootElement));
        Assert.False(host.HandleChange("n999", JsonDocument.Parse("\"x\"").RootElement));
    }
}
