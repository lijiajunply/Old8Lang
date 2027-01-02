using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Old8Lang.GuiLib;
using Old8Lang.GuiLib.Web;
using Old8Lang.GuiLib.Web.Local;

namespace Old8Lang.Tests.Libraries.Gui;

[Collection("Sequential")]
public class LocalWebGuiDesktopTests
{
    private sealed class RunningDesktop : IDisposable
    {
        public LocalWebGuiDesktop Desktop { get; }
        public GuiSession Session { get; }
        public GuiState Count { get; } = new(0);
        public GuiState Name { get; } = new("");
        public Thread Thread { get; }
        public StringWriter UrlWriter { get; } = new();

        public RunningDesktop(string scriptTitle = "Counter")
        {
            Desktop = new LocalWebGuiDesktop(0, openBrowser: false, urlWriter: UrlWriter);
            Func<GuiView> body = () => new StackGuiView(GuiStackOrientation.Vertical,
            [
                new TextGuiView("计数 " + Count.Get()),
                new ButtonGuiView("加一", () => Count.Set((int)Count.Get() + 1)).Key("inc"),
                new TextFieldGuiView("名字", Name.Bind()).Key("name")
            ]);
            Session = new GuiSession(body, post: action => Desktop.Post(action));
            Thread = new Thread(() => Desktop.Run(scriptTitle, Session)) { IsBackground = true };
            Thread.Start();
            SpinWait.SpinUntil(() => Desktop.LaunchUrl is not null, TimeSpan.FromSeconds(5));
            Assert.NotNull(Desktop.LaunchUrl);
        }

        public int Port => Desktop.Port;

        public void Dispose()
        {
            Desktop.RequestClose();
            Assert.True(Thread.Join(TimeSpan.FromSeconds(5)));
            Desktop.Dispose();
        }
    }

    private static async Task<HttpResponseMessage> GetAsync(string url, string? host = null)
    {
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (host is not null)
        {
            request.Headers.Host = host;
        }

        try
        {
            return await client.SendAsync(request);
        }
        catch
        {
            throw;
        }
    }

    [Fact]
    public async Task Http_RequiresToken_IssuesCookieAndSecurityHeaders_AndRejectsBadHost()
    {
        using var running = new RunningDesktop();
        var port = running.Port;
        var token = running.Desktop.LaunchUrl!.Split("token=")[1];

        var noToken = await GetAsync($"http://127.0.0.1:{port}/");
        Assert.Equal(HttpStatusCode.Forbidden, noToken.StatusCode);

        var badHost = await GetAsync($"http://127.0.0.1:{port}/?token={token}", host: $"evil.example:{port}");
        Assert.Equal(HttpStatusCode.Forbidden, badHost.StatusCode);

        var ok = await GetAsync($"http://127.0.0.1:{port}/?token={token}");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var html = await ok.Content.ReadAsStringAsync();
        Assert.Contains("/o8-gui-dom.js", html);
        Assert.Contains("data-single-window=\"true\"", html);
        Assert.Contains("Content-Security-Policy", ok.Headers.ToString());
        Assert.Contains("default-src 'self'", string.Join(";", ok.Headers.GetValues("Content-Security-Policy")));
        var setCookie = ok.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("o8_gui_session=", setCookie);
        Assert.Contains("HttpOnly", setCookie);
        Assert.Contains("SameSite=Strict", setCookie);

        var script = await GetAsync($"http://127.0.0.1:{port}/o8-gui-dom.js");
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
        var js = await script.Content.ReadAsStringAsync();
        Assert.Contains("textContent", js);
        Assert.DoesNotContain("innerHTML", js);

        var css = await GetAsync($"http://127.0.0.1:{port}/o8-gui.css");
        Assert.Equal(HttpStatusCode.OK, css.StatusCode);
        Assert.Contains("max-height: 320px", await css.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task WebSocket_RejectsBadOrigin_AndReplaysMountThenAppliesClicks()
    {
        using var running = new RunningDesktop();
        var port = running.Port;
        var token = running.Desktop.LaunchUrl!.Split("token=")[1];

        using (var bad = new ClientWebSocket())
        {
            bad.Options.SetRequestHeader("Origin", "http://evil.example");
            await Assert.ThrowsAnyAsync<WebSocketException>(() =>
                bad.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws?token={token}"), CancellationToken.None));
        }

        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{port}");
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws?token={token}"), CancellationToken.None);

        var mount = await ReceiveJsonAsync(socket);
        Assert.Equal("mount", mount.GetProperty("type").GetString());
        Assert.Equal("w1", mount.GetProperty("windowId").GetString());
        Assert.Equal("Counter", mount.GetProperty("title").GetString());
        var incId = mount.GetProperty("root").GetProperty("children")[1].GetProperty("nodeId").GetString()!;

        await SendJsonAsync(socket, $"{{\"type\":\"click\",\"windowId\":\"w1\",\"nodeId\":\"{incId}\"}}");
        var update = await ReceiveJsonAsync(socket);
        Assert.Equal("update", update.GetProperty("type").GetString());
        Assert.Contains("计数 1", update.GetProperty("root").GetProperty("children")[0].GetProperty("text").GetString());
        Assert.Equal(1, running.Count.Get());

        // 畸形帧被忽略且连接保持可用。
        await SendJsonAsync(socket, "{not json");
        await SendJsonAsync(socket, "{\"type\":\"click\",\"windowId\":\"w1\",\"nodeId\":\"missing\"}");
        await SendJsonAsync(socket, $"{{\"type\":\"click\",\"windowId\":\"w1\",\"nodeId\":\"{incId}\"}}");
        var second = await ReceiveJsonAsync(socket);
        Assert.Contains("计数 2", second.GetProperty("root").GetProperty("children")[0].GetProperty("text").GetString());
        Assert.NotEqual(0, running.Desktop.InvalidFrameCount);

        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
    }

    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public async Task ReconnectWithinGraceReplaysLatestSnapshot_AndNewTabReplacesOld()
    {
        using var running = new RunningDesktop();
        var port = running.Port;
        var token = running.Desktop.LaunchUrl!.Split("token=")[1];
        var cookie = $"o8_gui_session={token}";

        var first = new ClientWebSocket();
        first.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{port}");
        first.Options.SetRequestHeader("Cookie", cookie);
        await first.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), CancellationToken.None);
        var mount = await ReceiveJsonAsync(first);
        var incId = mount.GetProperty("root").GetProperty("children")[1].GetProperty("nodeId").GetString()!;
        await SendJsonAsync(first, $"{{\"type\":\"click\",\"windowId\":\"w1\",\"nodeId\":\"{incId}\"}}");
        await ReceiveJsonAsync(first);

        // 新标签接管：旧连接收到 4000 关闭码，新连接收到最新快照（计数 1）。
        using var second = new ClientWebSocket();
        second.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{port}");
        second.Options.SetRequestHeader("Cookie", cookie);
        await second.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), CancellationToken.None);
        var replay = await ReceiveJsonAsync(second);
        Assert.Equal("mount", replay.GetProperty("type").GetString());
        Assert.Contains("计数 1", replay.GetProperty("root").GetProperty("children")[0].GetProperty("text").GetString());

        var closeBuffer = new byte[1024];
        using var closeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var closeResult = await first.ReceiveAsync(closeBuffer, closeTimeout.Token);
        Assert.Equal(WebSocketMessageType.Close, closeResult.MessageType);
        Assert.Equal(4000, (int)first.CloseStatus!.Value);

        // 断开后 1.5 秒内刷新重连：快照重放且会话不关闭。
        var third = new ClientWebSocket();
        third.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{port}");
        third.Options.SetRequestHeader("Cookie", cookie);
        await third.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), CancellationToken.None);
        await ReceiveJsonAsync(third);
        await third.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        await Task.Delay(300);
        Assert.False(running.Session.IsClosed);

        using var fourth = new ClientWebSocket();
        fourth.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{port}");
        fourth.Options.SetRequestHeader("Cookie", cookie);
        await fourth.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), CancellationToken.None);
        var replay2 = await ReceiveJsonAsync(fourth);
        Assert.Equal("mount", replay2.GetProperty("type").GetString());
        Assert.False(running.Session.IsClosed);

        // 关闭所有连接后超过宽限期：主会话视为关页而关闭。
        await fourth.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        Assert.True(SpinWait.SpinUntil(() => running.Session.IsClosed, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Http_RejectsDuplicateHost_AndClosesSlowIncompleteRequest()
    {
        using var running = new RunningDesktop();
        var port = running.Port;
        var token = running.Desktop.LaunchUrl!.Split("token=")[1];

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, port);
            var stream = client.GetStream();
            var request = $"GET /?token={token} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nHost: 127.0.0.1:{port}\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
            var buffer = new byte[4096];
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var read = await stream.ReadAsync(buffer, timeout.Token);
            var response = Encoding.ASCII.GetString(buffer, 0, read);
            Assert.StartsWith("HTTP/1.1 400", response);
            Assert.Contains("Duplicate Host", response);
        }

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, port);
            var stream = client.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: 127.0.0.1:" + port));
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            var buffer = new byte[64];
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            while (true)
            {
                try
                {
                    var read = await stream.ReadAsync(buffer, timeout.Token);
                    if (read == 0) break;
                }
                catch (IOException)
                {
                    break;
                }
            }

            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(5), "未完成请求头应在超时后断开");
        }
    }

    [Fact]
    public async Task WebSocket_AcceptsFragmentedFrame_AndClosesOversizeFrameWithMessageTooBig()
    {
        using var running = new RunningDesktop();
        var port = running.Port;
        var token = running.Desktop.LaunchUrl!.Split("token=")[1];
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{port}");
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws?token={token}"), CancellationToken.None);
        var mount = await ReceiveJsonAsync(socket);
        var incId = mount.GetProperty("root").GetProperty("children")[1].GetProperty("nodeId").GetString()!;

        var payload = Encoding.UTF8.GetBytes($"{{\"type\":\"click\",\"windowId\":\"w1\",\"nodeId\":\"{incId}\"}}");
        var split = payload.Length / 2;
        await socket.SendAsync(payload.AsMemory(0, split), WebSocketMessageType.Text, false, CancellationToken.None);
        await socket.SendAsync(payload.AsMemory(split), WebSocketMessageType.Text, true, CancellationToken.None);
        var update = await ReceiveJsonAsync(socket);
        Assert.Equal("update", update.GetProperty("type").GetString());
        Assert.Equal(1, running.Count.Get());

        var oversized = Encoding.UTF8.GetBytes(new string('x', GuiWebProtocol.MaxInboundFrameBytes + 1));
        await socket.SendAsync(oversized, WebSocketMessageType.Text, true, CancellationToken.None);
        var buffer = new byte[64 * 1024];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, timeout.Token);
        } while (result.MessageType != WebSocketMessageType.Close);

        Assert.Equal(WebSocketCloseStatus.MessageTooBig, socket.CloseStatus);
    }

    [Fact]
    public async Task Post_AfterRunEnded_IsSilentlyDropped()
    {
        using var running = new RunningDesktop();
        running.Desktop.RequestClose();
        Assert.True(running.Thread.Join(TimeSpan.FromSeconds(5)));
        var ran = false;
        running.Desktop.Post(() => ran = true);
        await Task.Delay(50);
        Assert.False(ran);
    }

    private static async Task<JsonElement> ReceiveJsonAsync(ClientWebSocket socket)
    {
        var buffer = new byte[64 * 1024];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var message = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, timeout.Token);
            message.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);

        return JsonDocument.Parse(message.ToArray()).RootElement.Clone();
    }

    private static Task SendJsonAsync(ClientWebSocket socket, string json) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);
}
