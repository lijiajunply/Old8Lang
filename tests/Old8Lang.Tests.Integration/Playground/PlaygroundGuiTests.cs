using System.Text;
using System.Text.Json;
using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Playground;

/// <summary>Playground WASM 托管 GUI 生命周期：首帧、交互回调、关闭后续执行与停止取消。</summary>
[Collection("Sequential")]
public class PlaygroundGuiTests
{
    private const string InteractiveScript = """
        import "Gui"
        count <- Gui.State(0)
        func Body() {
            return Gui.VStack([
                Gui.Text("计数=" + count.Get().ToStr()),
                Gui.Button("加一", () -> { count.Set(count.Get() + 1); PrintLine("clicked") })
            ])
        }
        Gui.Run("托管预览", Body)
        PrintLine("after=" + count.Get().ToStr())
        """;

    [Fact]
    public async Task GuiRun_MountsInteractsPrintsCallbackOutputAndRunsAfterStatements()
    {
        var frames = new List<string>();
        var output = new StringBuilder();
        var runner = new PlaygroundRunner(frames.Add);

        // RunAsync 同步执行到 Gui.Run 挂起点，返回未完成任务；此时首帧 mount 已发出。
        var running = runner.RunAsync(InteractiveScript, "", text => output.Append(text));
        Assert.False(running.IsCompleted);
        var mount = FindFrame(frames, "mount");
        Assert.Equal("托管预览", mount.GetProperty("title").GetString());
        var windowId = mount.GetProperty("windowId").GetString()!;
        var buttonId = FindNode(mount.GetProperty("root"), node =>
            node.GetProperty("kind").GetString() == "button");

        Assert.True(runner.DeliverGuiEvent(JsonSerializer.Serialize(new
        {
            type = "click",
            windowId,
            nodeId = buttonId
        })));
        var update = FindFrame(frames, "update");
        Assert.Contains(AllNodes(update.GetProperty("root")), node =>
            node.GetProperty("kind").GetString() == "text" &&
            node.TryGetProperty("text", out var text) && text.GetString() == "计数=1");

        Assert.True(runner.DeliverGuiEvent(JsonSerializer.Serialize(new { type = "windowClosed", windowId })));
        var result = await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Empty(result.Diagnostics);
        Assert.Equal("clicked\nafter=1\n", output.ToString());
        Assert.Contains(frames, frame => JsonDocument.Parse(frame).RootElement.GetProperty("type").GetString() == "close");
    }

    [Fact]
    public async Task GuiRun_StopCancellationClosesSessionSkipsPostStatementsAndAllowsNextRun()
    {
        const string script = """
            import "Gui"
            func Body() {
                return Gui.Text("等待")
            }
            Gui.Run("停止", Body)
            PrintLine("不应执行")
            """;
        var frames = new List<string>();
        var output = new StringBuilder();
        var runner = new PlaygroundRunner(frames.Add);
        using var cancellation = new CancellationTokenSource();
        var running = runner.RunAsync(script, "", text => output.Append(text), cancellation.Token);
        Assert.False(running.IsCompleted);
        var mount = FindFrame(frames, "mount");
        Assert.Equal("停止", mount.GetProperty("title").GetString());

        cancellation.Cancel();
        var result = await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotEqual(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal(string.Empty, output.ToString());
        Assert.Contains(frames, frame => JsonDocument.Parse(frame).RootElement.GetProperty("type").GetString() == "close");
        Assert.Equal(string.Empty, output.ToString());

        output.Clear();
        var next = await runner.RunAsync("PrintLine(\"恢复\")", "", text => output.Append(text));
        Assert.Equal(PlaygroundStatus.Succeeded, next.Status);
        Assert.Equal("恢复\n", output.ToString());
    }

    [Fact]
    public async Task GuiRun_InsideSyncFunctionDuringAsyncExecution_IsRejectedWithoutOrphanPendingTask()
    {
        const string script = """
            import "Gui"
            func Body() { return Gui.Text("ok") }
            func syncCall() {
                Gui.Run("非法嵌套", Body)
            }
            func syncWrap() {
                syncCall()
            }
            async func worker() {
                syncWrap()
            }
            try {
                await worker()
                PrintLine("unexpected")
            } catch e {
                PrintLine("rejected:" + e.Type)
            }
            Gui.Run("合法窗口", Body)
            PrintLine("after")
            """;
        var frames = new List<string>();
        var output = new StringBuilder();
        var runner = new PlaygroundRunner(frames.Add);
        var running = runner.RunAsync(script, "", text => output.Append(text));
        var mount = frames.Select(frame => JsonDocument.Parse(frame).RootElement.Clone())
            .LastOrDefault(frame => frame.GetProperty("type").GetString() == "mount");
        Assert.Equal("合法窗口", mount.GetProperty("title").GetString());
        var windowId = mount.GetProperty("windowId").GetString()!;
        Assert.True(runner.DeliverGuiEvent(JsonSerializer.Serialize(new { type = "windowClosed", windowId })));
        var result = await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Contains("rejected:", output.ToString());
        Assert.DoesNotContain("unexpected", output.ToString());
        Assert.EndsWith("after\n", output.ToString());
    }

    [Fact]
    public async Task GuiRun_InsideButtonCallback_IsRejectedAndDoesNotDeadlock()
    {
        const string script = """
            import "Gui"
            func NestedBody() { return Gui.Text("nested") }
            func Nested() {
                Gui.Run("嵌套", NestedBody)
            }
            func Body() {
                return Gui.VStack([
                    Gui.Text("main"),
                    Gui.Button("嵌套运行", Nested)
                ])
            }
            Gui.Run("主窗口", Body)
            """;
        var frames = new List<string>();
        var runner = new PlaygroundRunner(frames.Add);
        var running = runner.RunAsync(script, "", _ => { });
        var mount = frames.Select(frame => JsonDocument.Parse(frame).RootElement.Clone())
            .Last(frame => frame.GetProperty("type").GetString() == "mount");
        var windowId = mount.GetProperty("windowId").GetString()!;
        var buttonId = FindNode(mount.GetProperty("root"), node =>
            node.GetProperty("kind").GetString() == "button");
        Assert.True(runner.DeliverGuiEvent(JsonSerializer.Serialize(new
        {
            type = "click", windowId, nodeId = buttonId
        })));
        var result = await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(PlaygroundStatus.Failed, result.Status);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains("不支持异步 GUI 挂起"));

        // 同一 Runner 下一次运行不受上一次错误影响，也不遗留宿主挂起任务。
        var next = await runner.RunAsync("PrintLine(\"恢复\")", "", _ => { });
        Assert.Equal(PlaygroundStatus.Succeeded, next.Status);
    }

    [Fact]
    public async Task GuiRun_SynchronousExecutionPathRejectsHostedDesktopWithClearMessage()
    {
        const string script = """
            import "Gui"
            func Body() { return Gui.Text("同步不可用") }
            Gui.Run("同步", Body)
            """;
        var output = new StringBuilder();
        var result = new PlaygroundRunner(_ => { }).Run(script, "", text => output.Append(text));

        Assert.Equal(PlaygroundStatus.Failed, result.Status);
        Assert.Empty(output.ToString());
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains("不支持异步 GUI 挂起"));
    }

    [Fact]
    public async Task GuiRun_SecondInteractiveRunAfterNormalCloseWorks()
    {
        var frames = new List<string>();
        var output = new StringBuilder();
        var runner = new PlaygroundRunner(frames.Add);
        for (var i = 0; i < 2; i++)
        {
            var running = runner.RunAsync(InteractiveScript, "", text => output.Append(text));
            var mount = FindFrame(frames, "mount");
            var windowId = mount.GetProperty("windowId").GetString()!;
            Assert.True(runner.DeliverGuiEvent(JsonSerializer.Serialize(new { type = "windowClosed", windowId })));
            var result = await running.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
            frames.Clear();
        }

        Assert.Equal(2, output.ToString().Split("after=0\n").Length - 1);
        Assert.DoesNotContain("clicked", output.ToString());
    }

    private static JsonElement FindFrame(List<string> frames, string type) =>
        frames.Select(frame => JsonDocument.Parse(frame).RootElement.Clone())
            .Last(frame => frame.GetProperty("type").GetString() == type);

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
