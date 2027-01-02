using System.Text.Json;
using Old8Lang.GuiLib;
using Old8Lang.GuiLib.Web;

namespace Old8Lang.Tests.Libraries.Gui;

public class WasmWebGuiDesktopTests
{
    [Fact]
    public async Task HostedSession_MountsUpdatesOnClickAndChangeAndClosesOnWindowClosed()
    {
        var frames = new List<string>();
        var desktop = new WasmWebGuiDesktop(frames.Add);
        var count = new GuiState(0);
        var text = new GuiState("x");

        var running = GuiApplication.RunHostedAsync(desktop, "WASM 测试", () =>
            new StackGuiView(GuiStackOrientation.Vertical,
            [
                new TextGuiView("count=" + count.Get()),
                new ButtonGuiView("加一", () => count.Set((int)count.Get() + 1)),
                new TextFieldGuiView("名字", text.Bind())
            ]), CancellationToken.None);

        var mount = LastFrame(frames, "mount");
        Assert.Equal("WASM 测试", mount.GetProperty("title").GetString());
        Assert.Equal("w1", mount.GetProperty("windowId").GetString());
        var root = mount.GetProperty("root");
        var buttonId = FindNode(root, node => node.GetProperty("kind").GetString() == "button");
        var fieldId = FindNode(root, node => node.GetProperty("kind").GetString() == "textField");

        Assert.True(desktop.DeliverEvent($$"""{"type":"click","windowId":"w1","nodeId":"{{buttonId}}"}"""));
        var updated = LastFrame(frames, "update");
        Assert.Contains(AllNodes(updated.GetProperty("root")), node =>
            node.GetProperty("kind").GetString() == "text" &&
            node.TryGetProperty("text", out var textValue) &&
            textValue.GetString() == "count=1");

        Assert.True(desktop.DeliverEvent($$"""{"type":"change","windowId":"w1","nodeId":"{{fieldId}}","value":"小明"}"""));
        Assert.Equal("小明", text.Get());

        Assert.True(desktop.DeliverEvent("""{"type":"windowClosed","windowId":"w1"}"""));
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        _ = LastFrame(frames, "close");
        Assert.False(desktop.IsRunning);
    }

    [Fact]
    public async Task HostedSession_IgnoresMalformedAndUnknownFrames()
    {
        var frames = new List<string>();
        var desktop = new WasmWebGuiDesktop(frames.Add);
        var running = GuiApplication.RunHostedAsync(desktop, "Malformed", () => new TextGuiView("ok"),
            CancellationToken.None);

        Assert.False(desktop.DeliverEvent("not json"));
        Assert.False(desktop.DeliverEvent("""{"type":"click","windowId":"missing","nodeId":"n1"}"""));
        Assert.False(desktop.DeliverEvent("""{"type":"change","windowId":"w1","nodeId":"nope","value":true}"""));
        Assert.Equal(3, desktop.InvalidFrameCount);
        Assert.True(desktop.IsRunning);

        Assert.True(desktop.DeliverEvent("""{"type":"windowClosed","windowId":"w1"}"""));
        await running.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task HostedSession_FirstRenderErrorPropagatesOriginalExceptionAndClosesHost()
    {
        var frames = new List<string>();
        var desktop = new WasmWebGuiDesktop(frames.Add);
        var error = await Assert.ThrowsAsync<GuiException>(() => GuiApplication.RunHostedAsync(desktop, "Bad",
            () => throw new GuiException("首帧失败"), CancellationToken.None));

        Assert.Contains("首帧失败", error.Message);
        Assert.Contains(frames, frame => JsonDocument.Parse(frame).RootElement.GetProperty("type").GetString() == "close");
        Assert.False(desktop.IsRunning);
    }

    [Fact]
    public async Task HostedSession_CancellationClosesSessionsAndPropagatesCancellation()
    {
        var frames = new List<string>();
        var desktop = new WasmWebGuiDesktop(frames.Add);
        using var cancellation = new CancellationTokenSource();
        var running = GuiApplication.RunHostedAsync(desktop, "Cancel", () => new TextGuiView("等待"),
            cancellation.Token);
        Assert.Contains(frames, frame => JsonDocument.Parse(frame).RootElement.GetProperty("type").GetString() == "mount");

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains(frames, frame => JsonDocument.Parse(frame).RootElement.GetProperty("type").GetString() == "close");
        Assert.False(desktop.IsRunning);
    }

    [Fact]
    public async Task HostedSession_OpenWindowMountsChildAndClosingChildKeepsMain()
    {
        var frames = new List<string>();
        var desktop = new WasmWebGuiDesktop(frames.Add);
        var running = GuiApplication.RunHostedAsync(desktop, "主窗口", () =>
            new StackGuiView(GuiStackOrientation.Vertical,
            [
                new TextGuiView("main"),
                new ButtonGuiView("开窗", () => GuiApplication.OpenWindow(desktop, "子窗口",
                    () => new TextGuiView("child")))
            ]), CancellationToken.None);

        var mainMount = LastFrame(frames, "mount");
        var buttonId = FindNode(mainMount.GetProperty("root"), node =>
            node.GetProperty("kind").GetString() == "button");
        Assert.True(desktop.DeliverEvent($$"""{"type":"click","windowId":"w1","nodeId":"{{buttonId}}"}"""));
        var childMount = frames.Select(frame => JsonDocument.Parse(frame).RootElement.Clone())
            .Last(frame => frame.GetProperty("type").GetString() == "mount" &&
                           frame.GetProperty("windowId").GetString() == "w2");
        Assert.Equal("子窗口", childMount.GetProperty("title").GetString());

        Assert.True(desktop.DeliverEvent("""{"type":"windowClosed","windowId":"w2"}"""));
        Assert.True(desktop.IsRunning);
        Assert.True(desktop.DeliverEvent("""{"type":"windowClosed","windowId":"w1"}"""));
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(desktop.IsRunning);
    }

    [Fact]
    public async Task Post_OutsideSessionIsDropped_AndInsideRunsInCapturedContext()
    {
        var desktop = new WasmWebGuiDesktop(_ => { });
        var calls = 0;
        desktop.Post(() => calls++);
        Assert.Equal(0, calls);

        var running = GuiApplication.RunHostedAsync(desktop, "Post", () => new TextGuiView("ok"),
            CancellationToken.None);
        desktop.Post(() => calls++);
        Assert.Equal(1, calls);
        Assert.True(desktop.DeliverEvent("""{"type":"windowClosed","windowId":"w1"}"""));
        await running.WaitAsync(TimeSpan.FromSeconds(5));

        desktop.Post(() => calls++);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void SynchronousRunAndOpenWindowOutsideSession_AreRejected()
    {
        var desktop = new WasmWebGuiDesktop(_ => { });
        Assert.Throws<GuiException>(() => desktop.Run("x", new GuiSession(() => new TextGuiView("x"))));
        Assert.Throws<GuiException>(() => desktop.OpenWindow("x", new GuiSession(() => new TextGuiView("x"))));
    }

    private static JsonElement LastFrame(List<string> frames, string type)
    {
        var last = frames.LastOrDefault(frame =>
            JsonDocument.Parse(frame).RootElement.GetProperty("type").GetString() == type);
        Assert.NotNull(last);
        return JsonDocument.Parse(last!).RootElement.Clone();
    }

    private static string FindNode(JsonElement node, Func<JsonElement, bool> predicate)
    {
        var found = AllNodes(node).FirstOrDefault(candidate => predicate(candidate));
        return found.ValueKind == JsonValueKind.Object
            ? found.GetProperty("nodeId").GetString()!
            : throw new InvalidOperationException("未找到匹配节点");
    }

    private static IEnumerable<JsonElement> AllNodes(JsonElement node)
    {
        yield return node;
        if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in children.EnumerateArray())
            {
                foreach (var descendant in AllNodes(child))
                {
                    yield return descendant;
                }
            }
        }

        if (node.TryGetProperty("child", out var single) && single.ValueKind == JsonValueKind.Object)
        {
            foreach (var descendant in AllNodes(single))
            {
                yield return descendant;
            }
        }
    }
}
