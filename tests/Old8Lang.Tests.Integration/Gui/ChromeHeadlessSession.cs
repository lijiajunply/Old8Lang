using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Old8Lang.Tests.Integration.Gui;

/// <summary>
/// 无头 Chrome 的极简 CDP 会话：启动独立用户目录、连接页面目标并通过 Runtime.evaluate 驱动 DOM。
/// </summary>
internal sealed class ChromeHeadlessSession : IAsyncDisposable
{
    private readonly Process _process;
    private readonly ClientWebSocket _socket;
    private readonly string _profileDirectory;
    private int _nextId;

    private ChromeHeadlessSession(Process process, ClientWebSocket socket, string profileDirectory)
    {
        _process = process;
        _socket = socket;
        _profileDirectory = profileDirectory;
    }

    public static string FindChrome()
    {
        var candidates = new List<string>
        {
            "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
            "/Applications/Chromium.app/Contents/MacOS/Chromium"
        };
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var name in new[] { "google-chrome", "google-chrome-stable", "chromium", "chromium-browser", "chrome" })
        {
            foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                candidates.Add(Path.Combine(directory, name));
            }
        }

        return candidates.FirstOrDefault(File.Exists)
               ?? throw new InvalidOperationException("找不到 Chrome/Chromium，无法运行 Web GUI 无头端到端测试");
    }

    public static async Task<ChromeHeadlessSession> StartAsync()
    {
        var chrome = FindChrome();
        var port = GetFreePort();
        var profile = Directory.CreateTempSubdirectory("o8-chrome-").FullName;
        var process = new Process
        {
            StartInfo = new ProcessStartInfo(chrome)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            }
        };
        foreach (var argument in new[]
                 {
                     "--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check",
                     "--disable-background-networking", $"--remote-debugging-port={port}",
                     $"--user-data-dir={profile}", "about:blank"
                 })
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        process.Start();
        var webSocketUrl = await WaitForTargetAsync(port).WaitAsync(TimeSpan.FromSeconds(20));
        var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri(webSocketUrl), CancellationToken.None);
        return new ChromeHeadlessSession(process, socket, profile);
    }

    public async Task NavigateAsync(string url)
    {
        await SendCommandAsync("Page.enable", new { });
        await SendCommandAsync("Runtime.enable", new { });
        await SendCommandAsync("Page.navigate", new { url });
    }

    public async Task<JsonElement> EvaluateAsync(string expression)
    {
        var result = await SendCommandAsync("Runtime.evaluate", new
        {
            expression,
            returnByValue = true,
            awaitPromise = true
        });
        if (result.TryGetProperty("exceptionDetails", out var exception))
        {
            throw new InvalidOperationException($"页面脚本异常: {exception}");
        }

        return result.GetProperty("result");
    }

    public async Task<string> EvaluateStringAsync(string expression)
    {
        var value = await EvaluateAsync(expression);
        return value.TryGetProperty("value", out var element)
            ? element.ValueKind == JsonValueKind.String ? element.GetString() ?? string.Empty : element.GetRawText()
            : string.Empty;
    }

    public async Task<bool> WaitUntilAsync(string expression, TimeSpan timeout, string description)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var value = await EvaluateAsync(expression);
            if (value.TryGetProperty("value", out var element) && element.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            await WaitTickAsync(40);
        }

        throw new TimeoutException($"等待页面条件超时: {description}");
    }

    public async Task ClickButtonByTextAsync(string label)
    {
        var clicked = await EvaluateStringAsync(
            $"(() => {{ const b = [...document.querySelectorAll('button.o8-btn')].find(x => x.textContent === {JsonSerializer.Serialize(label)}); if (!b) return 'missing'; b.click(); return 'ok'; }})()");
        if (clicked != "ok")
        {
            throw new InvalidOperationException($"找不到按钮: {label}");
        }
    }

    private async Task<JsonElement> SendCommandAsync(string method, object parameters)
    {
        var id = Interlocked.Increment(ref _nextId);
        var payload = JsonSerializer.Serialize(new { id, method, @params = parameters });
        await _socket.SendAsync(Encoding.UTF8.GetBytes(payload), WebSocketMessageType.Text, true,
            CancellationToken.None);
        var buffer = new byte[256 * 1024];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (true)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await _socket.ReceiveAsync(buffer, timeout.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    throw new InvalidOperationException("CDP 连接已关闭");
                }

                message.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            using var document = JsonDocument.Parse(message.ToArray());
            var root = document.RootElement;
            if (root.TryGetProperty("id", out var responseId) && responseId.GetInt32() == id)
            {
                if (root.TryGetProperty("error", out var error))
                {
                    throw new InvalidOperationException($"CDP 错误: {error}");
                }

                return root.GetProperty("result").Clone();
            }
        }
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<string> WaitForTargetAsync(int port)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        while (true)
        {
            try
            {
                var json = await client.GetStringAsync($"http://127.0.0.1:{port}/json/list");
                using var document = JsonDocument.Parse(json);
                foreach (var target in document.RootElement.EnumerateArray())
                {
                    if (target.TryGetProperty("type", out var type) && type.GetString() == "page" &&
                        target.TryGetProperty("webSocketDebuggerUrl", out var url) &&
                        url.GetString() is { Length: > 0 } wsUrl)
                    {
                        return wsUrl;
                    }
                }
            }
            catch (Exception caughtException) when (caughtException is HttpRequestException or TaskCanceledException
                                                          or JsonException or IOException)
            {
                // DevTools 端口尚未就绪。
            }

            await WaitTickAsync(100);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
        }
        catch (Exception caughtException) when (caughtException is WebSocketException or IOException or ObjectDisposedException)
        {
            // 忽略关闭失败
        }

        _socket.Dispose();
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(3000);
            }
        }
        catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // 忽略进程清理失败
        }

        _process.Dispose();
        try
        {
            if (Directory.Exists(_profileDirectory))
            {
                Directory.Delete(_profileDirectory, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException)
        {
            // 忽略临时目录清理失败
        }
    }
    private static async Task WaitTickAsync(int milliseconds)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(milliseconds));
        await timer.WaitForNextTickAsync();
    }

}
