using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using Old8Lang.GuiLib.Web;

namespace Old8Lang.GuiLib.Web.Local;

public sealed partial class LocalWebGuiDesktop
{
    private const int MaxHttpHeadBytes = 16 * 1024;
    private static readonly TimeSpan HttpHeadTimeout = TimeSpan.FromSeconds(2);
    private const string IndexHtml = """
        <!doctype html>
        <html lang="zh-CN">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Old8Lang GUI</title>
        <link rel="stylesheet" href="/o8-gui.css">
        </head>
        <body>
        <div id="o8-root" data-single-window="true"></div>
        <script src="/o8-gui-dom.js" defer></script>
        </body>
        </html>
        """;

    private static readonly Lazy<byte[]> ScriptBytes = new(() => ReadAsset("Old8Lang.GuiLib.Web.o8-gui-dom.js"));
    private static readonly Lazy<byte[]> StyleBytes = new(() => ReadAsset("Old8Lang.GuiLib.Web.o8-gui.css"));

    private void StartListener()
    {
        var listener = new TcpListener(IPAddress.Loopback, _requestedPort);
        listener.Start();
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var token = _acceptCts!.Token;
        _acceptTask = Task.Run(() => AcceptLoopAsync(listener, token));
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception caughtException) when (caughtException is OperationCanceledException or ObjectDisposedException
                                                          or SocketException or InvalidOperationException)
            {
                break;
            }

            _ = Task.Run(() => ServeClientAsync(client, cancellationToken));
        }
    }

    private async Task ServeClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var ownsClient = true;
        try
        {
            client.NoDelay = true;
            var stream = client.GetStream();
            var head = await ReadHttpHeadAsync(stream, cancellationToken).ConfigureAwait(false);
            if (head is null)
            {
                return;
            }

            var lines = head.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0)
            {
                return;
            }

            var requestLine = lines[0].Split(' ');
            if (requestLine.Length < 3 || !string.Equals(requestLine[0], "GET", StringComparison.Ordinal))
            {
                await WriteResponseAsync(stream, 400, "Bad Request", Encoding.UTF8.GetBytes("Bad Request"),
                    "text/plain; charset=utf-8", null, cancellationToken).ConfigureAwait(false);
                return;
            }

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var duplicateHost = false;
            for (var i = 1; i < lines.Length; i++)
            {
                var separator = lines[i].IndexOf(':');
                if (separator <= 0)
                {
                    continue;
                }

                var name = lines[i][..separator].Trim();
                if (!headers.TryAdd(name, lines[i][(separator + 1)..].Trim()) &&
                    string.Equals(name, "Host", StringComparison.OrdinalIgnoreCase))
                {
                    duplicateHost = true;
                }
            }

            if (duplicateHost)
            {
                await WriteResponseAsync(stream, 400, "Bad Request", Encoding.UTF8.GetBytes("Duplicate Host"),
                    "text/plain; charset=utf-8", null, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!headers.TryGetValue("Host", out var host) || !IsAllowedHost(host))
            {
                await WriteResponseAsync(stream, 403, "Forbidden", Encoding.UTF8.GetBytes("Invalid Host"),
                    "text/plain; charset=utf-8", null, cancellationToken).ConfigureAwait(false);
                return;
            }

            var target = requestLine[1];
            var question = target.IndexOf('?');
            var path = question < 0 ? target : target[..question];
            var query = question < 0 ? string.Empty : target[(question + 1)..];
            var queryToken = ExtractQueryToken(query);

            if (path == "/ws")
            {
                if (!string.Equals(headers.GetValueOrDefault("Upgrade"), "websocket", StringComparison.OrdinalIgnoreCase) ||
                    !headers.TryGetValue("Sec-WebSocket-Key", out var webSocketKey) ||
                    string.IsNullOrWhiteSpace(webSocketKey))
                {
                    await WriteResponseAsync(stream, 400, "Bad Request", Encoding.UTF8.GetBytes("Bad WebSocket request"),
                        "text/plain; charset=utf-8", null, cancellationToken).ConfigureAwait(false);
                    return;
                }

                if (!headers.TryGetValue("Origin", out var origin) || !IsAllowedOrigin(origin))
                {
                    await WriteResponseAsync(stream, 403, "Forbidden", Encoding.UTF8.GetBytes("Invalid Origin"),
                        "text/plain; charset=utf-8", null, cancellationToken).ConfigureAwait(false);
                    return;
                }

                var token = queryToken ?? ExtractCookieToken(headers);
                if (!IsValidToken(token))
                {
                    await WriteResponseAsync(stream, 403, "Forbidden", Encoding.UTF8.GetBytes("Invalid token"),
                        "text/plain; charset=utf-8", null, cancellationToken).ConfigureAwait(false);
                    return;
                }

                var accept = Convert.ToBase64String(SHA1.HashData(
                    Encoding.ASCII.GetBytes(webSocketKey + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                var handshake = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 101 Switching Protocols\r\n" +
                    "Upgrade: websocket\r\n" +
                    "Connection: Upgrade\r\n" +
                    $"Sec-WebSocket-Accept: {accept}\r\n\r\n");
                await stream.WriteAsync(handshake, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

                var socket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions
                {
                    IsServer = true,
                    KeepAliveInterval = TimeSpan.FromSeconds(30)
                });
                var connection = new WebSocketClientConnection(socket, client, OnWebSocketMessage, OnWebSocketClosed);
                ownsClient = false;
                if (!TryPost(() => AttachConnection(connection)))
                {
                    connection.Close(1001, "session ended");
                }
                return;
            }

            if (path == "/")
            {
                var cookieToken = ExtractCookieToken(headers);
                var authorized = IsValidToken(queryToken) || IsValidToken(cookieToken);
                if (!authorized)
                {
                    await WriteResponseAsync(stream, 403, "Forbidden", Encoding.UTF8.GetBytes("Forbidden"),
                        "text/plain; charset=utf-8", ContentSecurityPolicy(), cancellationToken).ConfigureAwait(false);
                    return;
                }

                string? setCookie = IsValidToken(queryToken)
                    ? $"o8_gui_session={_tokenHex}; HttpOnly; SameSite=Strict; Path=/"
                    : null;
                await WriteResponseAsync(stream, 200, "OK", Encoding.UTF8.GetBytes(IndexHtml),
                    "text/html; charset=utf-8", ContentSecurityPolicy(), cancellationToken, setCookie).ConfigureAwait(false);
                return;
            }

            if (path == "/o8-gui-dom.js")
            {
                await WriteResponseAsync(stream, 200, "OK", ScriptBytes.Value,
                    "text/javascript; charset=utf-8", ContentSecurityPolicy(), cancellationToken).ConfigureAwait(false);
                return;
            }

            if (path == "/o8-gui.css")
            {
                await WriteResponseAsync(stream, 200, "OK", StyleBytes.Value,
                    "text/css; charset=utf-8", ContentSecurityPolicy(), cancellationToken).ConfigureAwait(false);
                return;
            }

            await WriteResponseAsync(stream, 404, "Not Found", Encoding.UTF8.GetBytes("Not Found"),
                "text/plain; charset=utf-8", ContentSecurityPolicy(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 客户端提前断开或畸形请求：关闭该连接即可，不影响服务端事件循环。
        }
        finally
        {
            if (ownsClient)
            {
                client.Dispose();
            }
        }
    }

    private void OnWebSocketMessage(WebSocketClientConnection connection, byte[] payload)
    {
        _ = connection;
        if (!GuiWebProtocol.TryDeserializeInbound(payload, out var message) || message is null)
        {
            Interlocked.Increment(ref _invalidFrameCount);
            return;
        }

        Post(() => HandleInboundFrame(message));
    }

    private void OnWebSocketClosed(WebSocketClientConnection connection) => OnConnectionClosed(connection);

    private async Task<string?> ReadHttpHeadAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(HttpHeadTimeout);
        var builder = new StringBuilder();
        var single = new byte[1];
        try
        {
            while (builder.Length < MaxHttpHeadBytes)
            {
                var read = await stream.ReadAsync(single.AsMemory(0, 1), timeout.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    return null;
                }

                builder.Append((char)single[0]);
                var length = builder.Length;
                if (length >= 4 && builder[length - 4] == '\r' && builder[length - 3] == '\n' &&
                    builder[length - 2] == '\r' && builder[length - 1] == '\n')
                {
                    return builder.ToString(0, length - 4);
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        return null;
    }

    private bool IsAllowedHost(string host) =>
        string.Equals(host, $"127.0.0.1:{Port}", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(host, $"localhost:{Port}", StringComparison.OrdinalIgnoreCase);

    private bool IsAllowedOrigin(string origin) =>
        string.Equals(origin, $"http://127.0.0.1:{Port}", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(origin, $"http://localhost:{Port}", StringComparison.OrdinalIgnoreCase);

    private bool IsValidToken(string? provided)
    {
        if (string.IsNullOrEmpty(provided))
        {
            return false;
        }

        var expected = Encoding.UTF8.GetBytes(_tokenHex);
        var actual = Encoding.UTF8.GetBytes(provided.Trim());
        return actual.Length == expected.Length && CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static string? ExtractQueryToken(string query)
    {
        if (string.IsNullOrEmpty(query))
        {
            return null;
        }

        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var key = separator < 0 ? pair : pair[..separator];
            if (!string.Equals(Uri.UnescapeDataString(key), "token", StringComparison.Ordinal))
            {
                continue;
            }

            return separator < 0 ? string.Empty : Uri.UnescapeDataString(pair[(separator + 1)..]);
        }

        return null;
    }

    private static string? ExtractCookieToken(Dictionary<string, string> headers)
    {
        if (!headers.TryGetValue("Cookie", out var cookie) || string.IsNullOrWhiteSpace(cookie))
        {
            return null;
        }

        foreach (var part in cookie.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var item = part.Trim();
            const string prefix = "o8_gui_session=";
            if (item.StartsWith(prefix, StringComparison.Ordinal))
            {
                return item[prefix.Length..];
            }
        }

        return null;
    }

    private string ContentSecurityPolicy() =>
        $"default-src 'self'; connect-src 'self' ws://127.0.0.1:{Port} ws://localhost:{Port}; " +
        "script-src 'self'; style-src 'self'; img-src 'self' data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    private async Task WriteResponseAsync(NetworkStream stream, int statusCode, string reason, byte[] body,
        string contentType, string? contentSecurityPolicy, CancellationToken cancellationToken,
        string? setCookie = null)
    {
        var builder = new StringBuilder();
        builder.Append($"HTTP/1.1 {statusCode} {reason}\r\n");
        builder.Append($"Content-Type: {contentType}\r\n");
        builder.Append($"Content-Length: {body.Length}\r\n");
        builder.Append("Connection: close\r\n");
        builder.Append("Cache-Control: no-store\r\n");
        builder.Append("X-Content-Type-Options: nosniff\r\n");
        builder.Append("Referrer-Policy: no-referrer\r\n");
        if (contentSecurityPolicy is not null)
        {
            builder.Append($"Content-Security-Policy: {contentSecurityPolicy}\r\n");
        }

        if (setCookie is not null)
        {
            builder.Append($"Set-Cookie: {setCookie}\r\n");
        }

        builder.Append("\r\n");
        var headerBytes = Encoding.ASCII.GetBytes(builder.ToString());
        await stream.WriteAsync(headerBytes, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static byte[] ReadAsset(string resourceName)
    {
        using var stream = typeof(GuiWebProtocol).Assembly.GetManifestResourceStream(resourceName)
                           ?? throw new InvalidOperationException($"缺少内嵌资源 {resourceName}");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
