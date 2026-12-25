using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Old8Lang.Tests.LanguageServer.Protocol;

/// <summary>通过标准输入输出与真实语言服务器进程通信的最小客户端</summary>
internal sealed class StdioLspClient(Stream toServer, Stream fromServer)
{
    public static string LocateLanguageServerDll()
    {
        var baseDir = AppContext.BaseDirectory;
        var direct = Path.Combine(baseDir, "Old8Lang.LanguageServer.dll");
        if (File.Exists(direct))
        {
            return direct;
        }

        var dir = new DirectoryInfo(baseDir);
        while (dir != null)
        {
            var sln = Path.Combine(dir.FullName, "Old8Lang.slnx");
            if (File.Exists(sln))
            {
                var candidate = Path.Combine(dir.FullName, "Old8Lang.LanguageServer", "bin", "Debug", "net10.0", "Old8Lang.LanguageServer.dll");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            dir = dir.Parent;
        }

        return direct;
    }

    private int _nextId;
    private readonly Queue<(string Method, JToken Params)> _notifications = new();

    public async Task<JToken?> SendRequestAsync(string method, JToken? parameters, int timeoutMs = 15_000)
    {
        var id = Interlocked.Increment(ref _nextId);
        var msg = new JObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method
        };
        if (parameters != null) msg["params"] = parameters;
        await WriteFrameAsync(msg);

        using var cts = new CancellationTokenSource(timeoutMs);
        while (true)
        {
            var frame = await ReadFrameAsync(cts.Token);
            if (frame["method"] != null && frame["id"] != null)
            {
                await WriteFrameAsync(new JObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = frame["id"],
                    ["result"] = JValue.CreateNull()
                });
                continue;
            }
            if (frame["method"] != null && frame["id"] == null)
            {
                _notifications.Enqueue((frame["method"]!.ToString(), frame["params"] ?? new JObject()));
                continue;
            }
            if (frame["id"]?.Value<int>() == id)
            {
                if (frame["error"] != null)
                {
                    throw new InvalidOperationException($"LSP '{method}' error: {frame["error"]}");
                }
                return frame["result"];
            }
        }
    }

    public async Task SendNotificationAsync(string method, JToken? parameters)
    {
        var msg = new JObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method
        };
        if (parameters != null) msg["params"] = parameters;
        await WriteFrameAsync(msg);
    }

    public Task<JToken> WaitForNotificationAsync(string expectedMethod, int timeoutMs = 15_000) =>
        WaitForNotificationAsync(frame => frame["method"]?.ToString() == expectedMethod, timeoutMs);

    public Task<JToken> WaitForDiagnosticsAsync(string uri, int? version = null, int timeoutMs = 15_000) =>
        WaitForNotificationAsync(frame =>
        {
            if (frame["method"]?.ToString() != "textDocument/publishDiagnostics")
            {
                return false;
            }

            var parameters = frame["params"];
            if (parameters?["uri"]?.ToString() != uri)
            {
                return false;
            }

            return version is null || parameters["version"]?.Value<int>() == version.Value;
        }, timeoutMs);

    private async Task<JToken> WaitForNotificationAsync(Func<JObject, bool> matches, int timeoutMs)
    {
        var kept = new Queue<(string Method, JToken Params)>();
        while (_notifications.Count > 0)
        {
            var item = _notifications.Dequeue();
            var frame = new JObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = item.Method,
                ["params"] = item.Params
            };
            if (matches(frame))
            {
                while (_notifications.Count > 0) kept.Enqueue(_notifications.Dequeue());
                while (kept.Count > 0) _notifications.Enqueue(kept.Dequeue());
                return item.Params;
            }
            kept.Enqueue(item);
        }
        while (kept.Count > 0) _notifications.Enqueue(kept.Dequeue());

        using var cts = new CancellationTokenSource(timeoutMs);
        while (true)
        {
            var frame = await ReadFrameAsync(cts.Token);
            if (frame["method"] != null && frame["id"] != null)
            {
                await WriteFrameAsync(new JObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = frame["id"],
                    ["result"] = JValue.CreateNull()
                });
                continue;
            }
            if (frame["method"] != null && matches(frame))
            {
                return frame["params"] ?? new JObject();
            }
            if (frame["method"] != null)
            {
                _notifications.Enqueue((frame["method"]!.ToString(), frame["params"] ?? new JObject()));
            }
        }
    }

    private async Task WriteFrameAsync(JObject message)
    {
        var body = Encoding.UTF8.GetBytes(message.ToString(Formatting.None));
        var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        await toServer.WriteAsync(header);
        await toServer.WriteAsync(body);
        await toServer.FlushAsync();
    }

    private async Task<JObject> ReadFrameAsync(CancellationToken ct)
    {
        var contentLength = -1;
        var lineBytes = new List<byte>(64);
        var one = new byte[1];

        while (true)
        {
            var n = await fromServer.ReadAsync(one.AsMemory(0, 1), ct);
            if (n == 0) throw new EndOfStreamException("LanguageServer stdout closed.");

            if (one[0] == (byte)'\n')
            {
                if (lineBytes.Count > 0 && lineBytes[^1] == (byte)'\r')
                {
                    lineBytes.RemoveAt(lineBytes.Count - 1);
                }
                if (lineBytes.Count == 0 && contentLength >= 0)
                {
                    break;
                }
                var line = Encoding.ASCII.GetString([.. lineBytes]);
                lineBytes.Clear();
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    contentLength = int.Parse(line["Content-Length:".Length..].Trim());
                }
            }
            else
            {
                lineBytes.Add(one[0]);
            }
        }

        var body = new byte[contentLength];
        var read = 0;
        while (read < contentLength)
        {
            var n = await fromServer.ReadAsync(body.AsMemory(read, contentLength - read), ct);
            if (n == 0) throw new EndOfStreamException("LanguageServer stdout closed mid-body.");
            read += n;
        }

        return JObject.Parse(Encoding.UTF8.GetString(body));
    }
}
