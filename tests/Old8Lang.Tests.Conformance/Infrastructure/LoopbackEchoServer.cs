using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using MQTTnet;
using MQTTnet.Server;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 客户端契约用的本机服务：HTTP 与 WebSocket 共用一个端口，TCP 回显和 MQTT 各用一个端口。
/// 上传内容去掉 <c>File.FileWrite</c> 写入的 BOM。HTTP 响应内容为“方法 路径 [X-Token] 请求体”；<c>/missing</c> 返回 404，<c>/slow</c> 在服务停止前不响应，<c>/empty</c> 无内容。
/// </summary>
public sealed partial class LoopbackEchoServer : IDisposable
{
    private readonly HttpListener _http = new();
    private readonly TcpListener _tcp = new(IPAddress.Loopback, 0);

    /// <summary>最近一条 WebSocket 消息的类型与十六进制内容，经 <c>/last</c> 读取。</summary>
    private volatile string _lastMessage = "";

    private readonly MqttServer _mqtt;
    private readonly List<string> _mqttLog = [];
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int MqttPort { get; }
    public int HttpPort { get; }
    public int TcpPort { get; }

    public LoopbackEchoServer()
    {
        HttpPort = NetLib.WebApiHttpServer.FindAvailableLoopbackPort();
        _http.Prefixes.Add($"http://127.0.0.1:{HttpPort}/");
        _http.Start();
        _tcp.Start();
        TcpPort = ((IPEndPoint)_tcp.LocalEndpoint).Port;
        MqttPort = NetLib.WebApiHttpServer.FindAvailableLoopbackPort();
        _mqtt = StartMqtt(MqttPort);
        _ = AcceptHttp();
        _ = AcceptTcp();
    }

    /// <summary>MQTT 服务端收到的操作，每次有客户端连接时重新开始，经 <c>/mqtt</c> 读取。</summary>
    private MqttServer StartMqtt(int port)
    {
        var factory = new MqttFactory();
        var broker = factory.CreateMqttServer(factory.CreateServerOptionsBuilder()
            .WithDefaultEndpoint().WithDefaultEndpointPort(port).WithDefaultEndpointBoundIPAddress(IPAddress.Loopback).Build());
        broker.ClientConnectedAsync += e => Log($"connected {(e.UserName is { Length: > 0 } user ? user : "anonymous")}", restart: true);
        broker.ClientDisconnectedAsync += _ => Log("disconnected");
        broker.ClientSubscribedTopicAsync += e => Log($"sub {e.TopicFilter.Topic} {(int)e.TopicFilter.QualityOfServiceLevel}");
        broker.ClientUnsubscribedTopicAsync += e => Log($"unsub {e.TopicFilter}");
        broker.InterceptingPublishAsync += e => Log(
            $"pub {e.ApplicationMessage.Topic} [{Encoding.UTF8.GetString(e.ApplicationMessage.PayloadSegment)}] " +
            $"{(int)e.ApplicationMessage.QualityOfServiceLevel} {(e.ApplicationMessage.Retain ? "retain" : "once")}");
        broker.StartAsync().GetAwaiter().GetResult();
        return broker;

        Task Log(string entry, bool restart = false)
        {
            lock (_mqttLog)
            {
                if (restart) _mqttLog.Clear();
                _mqttLog.Add(entry);
            }

            return Task.CompletedTask;
        }
    }

    private string MqttLog()
    {
        lock (_mqttLog)
        {
            return string.Join(";", _mqttLog);
        }
    }

    private async Task AcceptHttp()
    {
        while (_http.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _http.GetContextAsync();
            }
            catch (Exception error) when (error is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            _ = Quietly(context.Request.IsWebSocketRequest ? EchoWebSocket(context) : Reply(context));
        }
    }

    private async Task AcceptTcp()
    {
        while (true)
        {
            TcpClient client;
            try
            {
                client = await _tcp.AcceptTcpClientAsync();
            }
            catch (Exception error) when (error is SocketException or ObjectDisposedException)
            {
                return;
            }

            _ = Quietly(EchoTcp(client));
        }
    }

    /// <summary>客户端可能提前断开，这不是服务端的失败。</summary>
    private static async Task Quietly(Task work)
    {
        try
        {
            await work;
        }
        catch (Exception error) when (error is IOException or HttpListenerException or ObjectDisposedException or WebSocketException)
        {
            // 客户端提前断开属于预期情况，服务端不将其视为失败。
        }
    }

    private async Task Reply(HttpListenerContext context)
    {
        var request = context.Request;
        using var reader = new StreamReader(request.InputStream, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();
        if (request.ContentType?.StartsWith("multipart/", StringComparison.Ordinal) == true)
        {
            body = string.Join(",", PartPattern().Matches(body).Select(m => $"{m.Groups[1].Value}:{m.Groups[2].Value}={m.Groups[3].Value.TrimStart('\uFEFF')}"));
        }

        var path = request.Url!.AbsolutePath;
        if (path == "/slow") await _stopped.Task;
        var type = request.ContentType is { } contentType && path == "/type" ? $" <{contentType}>" : "";
        var bytes = Encoding.UTF8.GetBytes(path == "/empty"
            ? ""
            : path == "/last" ? _lastMessage : path == "/mqtt" ? MqttLog() : $"{request.HttpMethod} {request.Url.PathAndQuery} [{request.Headers["X-Token"] ?? "none"}] {body}{type}");
        context.Response.StatusCode = path == "/missing" ? 404 : 200;
        await context.Response.OutputStream.WriteAsync(bytes);
        context.Response.Close();
    }

    private async Task EchoWebSocket(HttpListenerContext context)
    {
        using var socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
        var buffer = new byte[4096];
        while (socket.State == WebSocketState.Open)
        {
            var received = await socket.ReceiveAsync(buffer, CancellationToken.None);
            if (received.MessageType == WebSocketMessageType.Close)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                return;
            }

            _lastMessage = $"{received.MessageType}:{Convert.ToHexString(buffer, 0, received.Count)}";
            await socket.SendAsync(buffer.AsMemory(0, received.Count), received.MessageType, received.EndOfMessage, CancellationToken.None);
        }
    }

    private static async Task EchoTcp(TcpClient client)
    {
        using (client)
        {
            var stream = client.GetStream();
            var buffer = new byte[4096];
            int count;
            while ((count = await stream.ReadAsync(buffer)) > 0)
            {
                await stream.WriteAsync(buffer.AsMemory(0, count));
            }
        }
    }

    public void Dispose()
    {
        _stopped.TrySetResult();
        _http.Close();
        _tcp.Stop();
        _mqtt.Dispose();
    }

    [GeneratedRegex("""name="?([^";\r]+)"?; filename="?([^";\r]+)"?[^\r]*\r\n(?:[^\r]+\r\n)*\r\n([^\r]*)\r\n""")]
    private static partial Regex PartPattern();
}
