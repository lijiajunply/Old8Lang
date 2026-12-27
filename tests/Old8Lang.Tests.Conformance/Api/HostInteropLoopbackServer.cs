using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 宿主互操作契约用的本机服务。WebSocket 回显消息，收到 <c>close</c> 时正常关闭，收到 <c>abort</c> 时直接断开；
/// HTTP 依次返回表单各部分的“字段[:文件名]=内容”。
/// </summary>
public sealed partial class HostInteropLoopbackServer : IDisposable
{
    private readonly HttpListener _listener = new();

    public int Port { get; } = NetLib.WebApiHttpServer.FindAvailableLoopbackPort();

    public HostInteropLoopbackServer()
    {
        _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        _listener.Start();
        _ = AcceptAsync();
    }

    private async Task AcceptAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception error) when (error is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            _ = HandleAsync(context);
        }
    }

    private static async Task HandleAsync(HttpListenerContext context)
    {
        try
        {
            await (context.Request.IsWebSocketRequest ? EchoAsync(context) : ReplyAsync(context));
        }
        catch (Exception error) when (error is IOException or HttpListenerException or ObjectDisposedException or WebSocketException)
        {
            // 客户端提前断开不是服务端的失败。
        }
    }

    private static async Task ReplyAsync(HttpListenerContext context)
    {
        using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();
        var parts = PartPattern().Matches(body).Select(match =>
            $"{match.Groups[1].Value}{(match.Groups[2].Success ? ":" + match.Groups[2].Value : "")}={match.Groups[3].Value.TrimStart('\uFEFF')}");
        await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(string.Join(",", parts)));
        context.Response.Close();
    }

    private static async Task EchoAsync(HttpListenerContext context)
    {
        using var socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
        var buffer = new byte[4096];
        while (socket.State == WebSocketState.Open)
        {
            var received = await socket.ReceiveAsync(buffer, CancellationToken.None);
            var text = received.MessageType == WebSocketMessageType.Text
                ? Encoding.UTF8.GetString(buffer, 0, received.Count)
                : null;
            if (text == "abort")
            {
                socket.Abort();
                context.Response.Abort();
                return;
            }

            if (text == "close")
            {
                // 由服务端发起关闭时等到对方的关闭帧再释放；提前释放在 Windows 上会重置连接，客户端读不到关闭帧。
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                return;
            }

            if (received.MessageType == WebSocketMessageType.Close)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                return;
            }

            await socket.SendAsync(buffer.AsMemory(0, received.Count), received.MessageType, received.EndOfMessage,
                CancellationToken.None);
        }
    }

    public void Dispose() => _listener.Close();

    [GeneratedRegex("""name="?([^";\r]+)"?(?:; filename="?([^";\r]+)"?)?[^\r]*\r\n(?:[^\r]+\r\n)*\r\n([^\r]*)\r\n""")]
    private static partial Regex PartPattern();
}
