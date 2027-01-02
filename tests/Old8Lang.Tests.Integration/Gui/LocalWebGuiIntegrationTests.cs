using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Old8Lang.Bytecode;
using Old8Lang.Execution;
using Old8Lang.GuiLib.Web.Local;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Tests.Integration.Gui;

[Collection("Sequential")]
public class LocalWebGuiIntegrationTests
{
    private const string FixtureScript = """
        import "Gui"

        count <- Gui.State(0)
        name <- Gui.State("")
        agreed <- Gui.State(false)
        pick <- Gui.State("a")
        level <- Gui.State(0.5)

        async func Slow() {
            await Task.Delay(60)
            count.Set(count.Get() + 1)
        }

        func ChildBody() {
            return Gui.VStack([Gui.Text("子窗口:" + count.Get().ToStr())]).Padding(6)
        }

        func Body() {
            return Gui.VStack([
                Gui.Text("计数=" + count.Get().ToStr()).FontSize(18),
                Gui.Button("加一", () -> { count.Set(count.Get() + 1) }),
                Gui.Button("异步", Slow),
                Gui.Button("开窗", () -> { Gui.OpenWindow("子窗口", ChildBody) }),
                Gui.HStack([Gui.Text("横栈"), Gui.Text("内容")]).Spacing(8),
                Gui.VStack([Gui.Text("内边距")]).Padding(10),
                Gui.TextField("名字", name.Bind()),
                Gui.Checkbox("同意", agreed.Bind()),
                Gui.Select(["a", "b"], pick.Bind()),
                Gui.Slider(0.0, 1.0, level.Bind()),
                Gui.Scroll(Gui.VStack([Gui.Text("滚动")])),
                Gui.Table(["列一", "列二"], [{"列一": "1", "列二": "2"}]),
                Gui.Text("状态:" + name.Get() + "/" + agreed.Get().ToStr() + "/" + pick.Get() + "/" + level.Get().ToStr())
            ]).Spacing(6)
        }

        Gui.Run("全控件", Body)
        PrintLine("after=" + count.Get().ToStr() + "," + name.Get() + "," + agreed.Get().ToStr() + "," + pick.Get() + "," + level.Get().ToStr())
        """;

    [Theory]
    [InlineData("interpreter")]
    [InlineData("il")]
    [InlineData("vm")]
    public async Task FullFixture_AllControlsStateAsyncMultiWindowAndReplay_WorksInEveryMode(string mode)
    {
        var desktop = new LocalWebGuiDesktop(0, openBrowser: false, urlWriter: new StringWriter());
        var output = new StringWriter();
        Exception? scriptError = null;
        var scriptThread = new Thread(() =>
        {
            try
            {
                using var outScope = ExecutionOutput.PushOut(output);
                using var errScope = ExecutionOutput.PushError(output);
                RunScriptInMode(FixtureScript, desktop, mode);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                scriptError = ex;
            }
        }) { IsBackground = true };
        scriptThread.Start();
        try
        {
            Assert.True(SpinWait.SpinUntil(() => desktop.LaunchUrl is not null || scriptError is not null,
                TimeSpan.FromSeconds(10)), scriptError?.ToString() ?? "GUI 未启动");
            Assert.Null(scriptError);
            var port = desktop.Port;
            var token = desktop.LaunchUrl!.Split("token=")[1];

            using var socket = await ConnectAsync(port, token);
            var mount = await ReceiveAsync(socket);
            Assert.Equal("mount", mount.GetProperty("type").GetString());
            Assert.Equal("w1", mount.GetProperty("windowId").GetString());
            var root = mount.GetProperty("root");
            var allKinds = CollectNodes(root).Select(node => node.GetProperty("kind").GetString()).ToHashSet();
            foreach (var kind in new[]
                     {
                         "vstack", "hstack", "text", "button", "padding", "textField", "checkbox", "select", "slider",
                         "scroll", "table"
                     })
            {
                Assert.Contains(kind, allKinds);
            }

            var addId = FindButton(root, "加一");
            await SendAsync(socket, new { type = "click", windowId = "w1", nodeId = addId });
            var afterAdd = await ReceiveUntilAsync(socket, frame =>
                frame.GetProperty("type").GetString() == "update" && ContainsText(frame, "计数=1"));
            Assert.True(ContainsText(afterAdd, "计数=1"));

            var fieldId = FindByKindAndPlaceholder(root, "textField", "名字");
            await SendAsync(socket, new { type = "change", windowId = "w1", nodeId = fieldId, value = "小明" });
            await ReceiveUntilAsync(socket, frame => IsUpdateContaining(frame, "状态:小明/false/a/0.5"));

            var checkboxId = FindByKindLabel(root, "checkbox", "同意");
            await SendAsync(socket, new { type = "change", windowId = "w1", nodeId = checkboxId, value = true });
            await ReceiveUntilAsync(socket, frame => IsUpdateContaining(frame, "状态:小明/true/a/0.5"));

            var selectId = FindByKind(root, "select");
            await SendAsync(socket, new { type = "change", windowId = "w1", nodeId = selectId, value = "b" });
            await ReceiveUntilAsync(socket, frame => IsUpdateContaining(frame, "状态:小明/true/b/0.5"));

            var sliderId = FindByKind(root, "slider");
            await SendAsync(socket, new { type = "change", windowId = "w1", nodeId = sliderId, value = 0.25 });
            await ReceiveUntilAsync(socket, frame => IsUpdateContaining(frame, "状态:小明/true/b/0.25"));

            // 异步按钮：先收到 busy=true 回执，再收到计数更新与 busy=false 回执。
            var slowId = FindButton(root, "异步");
            await SendAsync(socket, new { type = "click", windowId = "w1", nodeId = slowId });
            var sawBusy = false;
            var sawCount = false;
            var sawBusyCleared = false;
            await ReceiveUntilAsync(socket, frame =>
            {
                var type = frame.GetProperty("type").GetString();
                if (type == "busy")
                {
                    if (frame.GetProperty("busy").GetBoolean()) sawBusy = true;
                    else sawBusyCleared = true;
                }
                else if (IsUpdateContaining(frame, "计数=2"))
                {
                    sawCount = true;
                }

                return sawBusy && sawCount && sawBusyCleared;
            });
            Assert.True(sawBusy);

            // 多窗口：点击开窗收到 w2 mount。
            var openId = FindButton(root, "开窗");
            await SendAsync(socket, new { type = "click", windowId = "w1", nodeId = openId });
            var windowMount = await ReceiveUntilAsync(socket, frame =>
                frame.GetProperty("type").GetString() == "mount" && frame.GetProperty("windowId").GetString() == "w2");
            Assert.Equal("子窗口", windowMount.GetProperty("title").GetString());
            Assert.True(ContainsText(windowMount, "子窗口:2"));

            // 新标签接管：旧连接收到 4000，新连接按打开顺序收到所有活动窗口快照。
            using var second = await ConnectAsync(port, token);
            var replayFirst = await ReceiveAsync(second);
            var replaySecond = await ReceiveAsync(second);
            Assert.Equal("w1", replayFirst.GetProperty("windowId").GetString());
            Assert.Equal("w2", replaySecond.GetProperty("windowId").GetString());
            Assert.True(ContainsText(replayFirst, "计数=2"));
            using (var closeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            {
                var buffer = new byte[1024];
                var close = await socket.ReceiveAsync(buffer, closeTimeout.Token);
                if (close.MessageType != WebSocketMessageType.Close)
                {
                    // 丢弃旧连接上排队中的帧，直到关闭帧。
                    while (close.MessageType != WebSocketMessageType.Close)
                    {
                        close = await socket.ReceiveAsync(buffer, closeTimeout.Token);
                    }
                }

                Assert.Equal(4000, (int)socket.CloseStatus!.Value);
            }

            await SendAsync(second, new { type = "windowClosed", windowId = "w1" });
            Assert.True(scriptThread.Join(TimeSpan.FromSeconds(10)), "脚本线程未在窗口关闭后结束");
            Assert.Null(scriptError);
            var text = output.ToString();
            Assert.Contains("after=2,小明,true,b,0.25", text);
        }
        finally
        {
            desktop.RequestClose();
            scriptThread.Join(TimeSpan.FromSeconds(3));
            desktop.Dispose();
        }
    }

    [Fact]
    public void FirstRenderFailure_DoesNotStartListener()
    {
        const string script = """
            import "Gui"
            func Body() { return 42 }
            Gui.Run("坏首帧", Body)
            """;
        var desktop = new LocalWebGuiDesktop(0, openBrowser: false, urlWriter: new StringWriter());
        var error = Assert.Throws<Old8Lang.Error.Old8Exception>(() => RunScriptInMode(script, desktop, "interpreter"));
        Assert.Contains("Gui.Run", error.Message);
        Assert.Null(desktop.LaunchUrl);
        Assert.Equal(0, desktop.Port);
    }

    [Theory]
    [InlineData("interpreter")]
    [InlineData("il")]
    [InlineData("vm")]
    public async Task CallbackError_ClosesSessionAndPropagatesToScript(string mode)
    {
        const string script = """
            import "Gui"
            func Explode() { throw "web boom" }
            func Body() {
                return Gui.VStack([Gui.Button("炸", Explode), Gui.Text("ok")])
            }
            Gui.Run("错误", Body)
            """;
        var desktop = new LocalWebGuiDesktop(0, openBrowser: false, urlWriter: new StringWriter());
        Exception? scriptError = null;
        var thread = new Thread(() =>
        {
            try
            {
                RunScriptInMode(script, desktop, mode);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                scriptError = ex;
            }
        }) { IsBackground = true };
        thread.Start();
        Assert.True(SpinWait.SpinUntil(() => desktop.LaunchUrl is not null || scriptError is not null,
            TimeSpan.FromSeconds(10)));
        var port = desktop.Port;
        var token = desktop.LaunchUrl!.Split("token=")[1];
        using var socket = await ConnectAsync(port, token);
        var mount = await ReceiveAsync(socket);
        var explodeId = FindButton(mount.GetProperty("root"), "炸");
        await SendAsync(socket, new { type = "click", windowId = "w1", nodeId = explodeId });
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "回调错误未关闭会话");
        Assert.NotNull(scriptError);
        Assert.Contains("web boom", scriptError!.ToString());
        desktop.Dispose();
    }

    private static async Task<ClientWebSocket> ConnectAsync(int port, string token)
    {
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{port}");
        socket.Options.SetRequestHeader("Cookie", $"o8_gui_session={token}");
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), CancellationToken.None);
        return socket;
    }

    private static Task SendAsync(ClientWebSocket socket, object frame) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(frame)), WebSocketMessageType.Text, true,
            CancellationToken.None);

    private static async Task<JsonElement> ReceiveAsync(ClientWebSocket socket)
    {
        var buffer = new byte[256 * 1024];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var message = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, timeout.Token);
            message.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);

        return JsonDocument.Parse(message.ToArray()).RootElement.Clone();
    }

    private static async Task<JsonElement> ReceiveUntilAsync(ClientWebSocket socket, Func<JsonElement, bool> predicate)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        while (DateTime.UtcNow < deadline)
        {
            var frame = await ReceiveAsync(socket);
            if (predicate(frame))
            {
                return frame;
            }
        }

        throw new TimeoutException("等待协议帧超时");
    }

    private static List<JsonElement> CollectNodes(JsonElement node)
    {
        var result = new List<JsonElement> { node };
        if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in children.EnumerateArray())
            {
                result.AddRange(CollectNodes(child));
            }
        }

        if (node.TryGetProperty("child", out var single) && single.ValueKind == JsonValueKind.Object)
        {
            result.AddRange(CollectNodes(single));
        }

        return result;
    }

    private static string FindButton(JsonElement root, string label) =>
        CollectNodes(root).First(node =>
            node.GetProperty("kind").GetString() == "button" &&
            node.TryGetProperty("label", out var value) && value.GetString() == label)
            .GetProperty("nodeId").GetString()!;

    private static string FindByKind(JsonElement root, string kind) =>
        CollectNodes(root).First(node => node.GetProperty("kind").GetString() == kind)
            .GetProperty("nodeId").GetString()!;

    private static string FindByKindLabel(JsonElement root, string kind, string label) =>
        CollectNodes(root).First(node =>
            node.GetProperty("kind").GetString() == kind &&
            node.TryGetProperty("label", out var value) && value.GetString() == label)
            .GetProperty("nodeId").GetString()!;

    private static string FindByKindAndPlaceholder(JsonElement root, string kind, string placeholder) =>
        CollectNodes(root).First(node =>
            node.GetProperty("kind").GetString() == kind &&
            node.TryGetProperty("placeholder", out var value) && value.GetString() == placeholder)
            .GetProperty("nodeId").GetString()!;

    private static bool IsUpdateContaining(JsonElement frame, string expected) =>
        frame.GetProperty("type").GetString() == "update" && ContainsText(frame, expected);

    private static bool ContainsText(JsonElement frame, string expected) =>
        frame.TryGetProperty("root", out var root) && root.ValueKind == JsonValueKind.Object &&
        CollectNodes(root).Any(node =>
            node.TryGetProperty("text", out var text) && text.GetString() == expected);

    private static void RunScriptInMode(string script, LocalWebGuiDesktop desktop, string mode)
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        builder.UseGuiDesktop(desktop);
        var host = builder.Build();
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(script, $"webgui_{mode}.old8");
        switch (mode)
        {
            case "interpreter":
                ast.Run(interpreter.Manager);
                break;
            case "il":
                Compiler.Compiler.Compile(ast, $"webgui_{mode}.old8", interpreter)();
                break;
            case "vm":
                var bytecode = host.CreateBytecodeCompiler().Compile(ast);
                host.CreateVirtualMachine(bytecode).Execute();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
        }
    }
}
