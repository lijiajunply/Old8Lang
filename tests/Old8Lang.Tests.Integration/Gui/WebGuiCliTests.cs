using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.Gui;

[Collection("Sequential")]
public class WebGuiCliTests
{
    private const string CloseOnConnectScript = """
        import "Gui"
        import "Args"
        func Body() { return Gui.VStack([Gui.Text("cli-ready")]) }
        Gui.Run("CLI", Body)
        PrintLine("done:" + Args.GetArgs().Count().ToStr())
        """;

    [Theory]
    [InlineData("--gui")]
    [InlineData("--gui bogus")]
    [InlineData("--gui-port")]
    [InlineData("--gui-port 0")]
    [InlineData("--gui-port 70000")]
    [InlineData("--gui-port abc")]
    public void InvalidGuiOptions_ExitOneWithDiagnostic(string optionText)
    {
        var directory = Directory.CreateTempSubdirectory("o8-webgui-cli-invalid-");
        try
        {
            var script = Path.Combine(directory.FullName, "main.old8");
            File.WriteAllText(script, "PrintLine(1)\n");
            var result = RunApp(directory.FullName, [.. optionText.Split(' '), "-f", script]);
            Assert.Equal(1, result.ExitCode);
            Assert.Contains("错误:", result.Stdout);
            Assert.Contains("--gui", optionText);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WebBackend_NoOpen_WritesUrlOnlyToStderr_AndStripsOptionsFromScriptArgs()
    {
        var directory = Directory.CreateTempSubdirectory("o8-webgui-cli-web-");
        try
        {
            var script = Path.Combine(directory.FullName, "main.old8");
            File.WriteAllText(script, CloseOnConnectScript);
            var port = GetFreePort();
            using var process = StartApp(directory.FullName,
                ["--gui", "web", "--gui-port", port.ToString(), "--no-open", "-f", script, "--", "hello"],
                extraEnvironment: null);
            var stderrTask = ReadUntilUrlAsync(process.StandardError, port);
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var url = await stderrTask.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Contains($"http://127.0.0.1:{port}/?token=", url);
            var token = url.Split("token=")[1].Trim();

            using var socket = await ConnectAsync(port, token);
            var mount = await ReceiveAsync(socket);
            Assert.Equal("mount", mount.GetProperty("type").GetString());
            await SendAsync(socket, """{"type":"windowClosed","windowId":"w1"}""");

            Assert.True(process.WaitForExit(20_000), "CLI 进程未在窗口关闭后退出");
            var stdout = await stdoutTask;
            Assert.Equal(0, process.ExitCode);
            Assert.Contains("done:1", stdout);
            Assert.DoesNotContain("http://", stdout);
            Assert.DoesNotContain("token=", stdout);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task EnvironmentVariable_SelectsWebBackendLazily()
    {
        var directory = Directory.CreateTempSubdirectory("o8-webgui-cli-env-");
        try
        {
            var script = Path.Combine(directory.FullName, "main.old8");
            File.WriteAllText(script, CloseOnConnectScript);
            var port = GetFreePort();
            using var process = StartApp(directory.FullName,
                ["--gui-port", port.ToString(), "--no-open", "-f", script],
                new Dictionary<string, string?> { ["OLD8_GUI_BACKEND"] = "web" });
            var url = await ReadUntilUrlAsync(process.StandardError, port).WaitAsync(TimeSpan.FromSeconds(20));
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var token = url.Split("token=")[1].Trim();

            using var socket = await ConnectAsync(port, token);
            await ReceiveAsync(socket);
            await SendAsync(socket, """{"type":"windowClosed","windowId":"w1"}""");
            Assert.True(process.WaitForExit(20_000));
            Assert.Equal(0, process.ExitCode);
            var stdout = await stdoutTask;
            Assert.Contains("done:0", stdout);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ProjectEnvFile_SelectsWebBackendAfterProjectEnvironmentLoad()
    {
        var directory = Directory.CreateTempSubdirectory("o8-webgui-cli-project-");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "o8package.json"),
                """{ "name": "webgui-env-project" }""");
            File.WriteAllText(Path.Combine(directory.FullName, ".old8env"), "OLD8_GUI_BACKEND=web\n");
            var script = Path.Combine(directory.FullName, "main.old8");
            File.WriteAllText(script, CloseOnConnectScript);
            var port = GetFreePort();
            using var process = StartApp(directory.FullName,
                ["--gui-port", port.ToString(), "--no-open", "-f", script],
                extraEnvironment: null);
            var url = await ReadUntilUrlAsync(process.StandardError, port).WaitAsync(TimeSpan.FromSeconds(20));
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var token = url.Split("token=")[1].Trim();
            using var socket = await ConnectAsync(port, token);
            await ReceiveAsync(socket);
            await SendAsync(socket, """{"type":"windowClosed","windowId":"w1"}""");
            Assert.True(process.WaitForExit(20_000));
            Assert.Equal(0, process.ExitCode);
            Assert.Contains("done:0", await stdoutTask);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ProjectScriptWithGuiOptions_SelectsWebBackendAndPort()
    {
        var directory = Directory.CreateTempSubdirectory("o8-webgui-cli-script-");
        try
        {
            var port = GetFreePort();
            File.WriteAllText(Path.Combine(directory.FullName, "o8package.json"),
                $$"""
                {
                  "name": "webgui-script-project",
                  "scripts": {
                    "web": "run --gui web --gui-port {{port}} --no-open -f main.old8"
                  }
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "main.old8"), CloseOnConnectScript);
            using var process = StartApp(directory.FullName, ["run", "web"], extraEnvironment: null);
            var stderrTask = ReadUntilUrlAsync(process.StandardError, port);
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var url = await stderrTask.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Contains($"http://127.0.0.1:{port}/?token=", url);
            var token = url.Split("token=")[1].Trim();
            using var socket = await ConnectAsync(port, token);
            await ReceiveAsync(socket);
            await SendAsync(socket, """{"type":"windowClosed","windowId":"w1"}""");
            Assert.True(process.WaitForExit(20_000));
            Assert.Equal(0, process.ExitCode);
            Assert.Contains("done:0", await stdoutTask);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CliGuiOption_OverridesEnvironmentBackend()
    {
        var directory = Directory.CreateTempSubdirectory("o8-webgui-cli-precedence-");
        try
        {
            var script = Path.Combine(directory.FullName, "main.old8");
            File.WriteAllText(script, CloseOnConnectScript);
            var port = GetFreePort();
            using var process = StartApp(directory.FullName,
                ["--gui", "web", "--gui-port", port.ToString(), "--no-open", "-f", script, "--", "x"],
                new Dictionary<string, string?> { ["OLD8_GUI_BACKEND"] = "bogus" });
            var url = await ReadUntilUrlAsync(process.StandardError, port).WaitAsync(TimeSpan.FromSeconds(20));
            var token = url.Split("token=")[1].Trim();
            using var socket = await ConnectAsync(port, token);
            await ReceiveAsync(socket);
            await SendAsync(socket, """{"type":"windowClosed","windowId":"w1"}""");
            Assert.True(process.WaitForExit(20_000));
            Assert.Equal(0, process.ExitCode);
            Assert.Contains("done:1", await process.StandardOutput.ReadToEndAsync());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CliGuiOptions_OverrideProjectScriptGuiDefaults()
    {
        var directory = Directory.CreateTempSubdirectory("o8-webgui-cli-script-defaults-");
        try
        {
            var port = GetFreePort();
            File.WriteAllText(Path.Combine(directory.FullName, "o8package.json"),
                """
                {
                  "name": "webgui-script-defaults",
                  "scripts": {
                    "web": "run --gui avalonia --gui-port 1 -f main.old8"
                  }
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "main.old8"), CloseOnConnectScript);
            using var process = StartApp(directory.FullName,
                ["--gui", "web", "--gui-port", port.ToString(), "--no-open", "run", "web"],
                extraEnvironment: null);
            var url = await ReadUntilUrlAsync(process.StandardError, port).WaitAsync(TimeSpan.FromSeconds(20));
            var token = url.Split("token=")[1].Trim();
            using var socket = await ConnectAsync(port, token);
            await ReceiveAsync(socket);
            await SendAsync(socket, """{"type":"windowClosed","windowId":"w1"}""");
            Assert.True(process.WaitForExit(20_000));
            Assert.Equal(0, process.ExitCode);
            Assert.Contains("done:0", await process.StandardOutput.ReadToEndAsync());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void DoubleDash_GuiOptionsAfterSeparator_ArePassedToScript()
    {
        var directory = Directory.CreateTempSubdirectory("o8-webgui-cli-passthrough-");
        try
        {
            var script = Path.Combine(directory.FullName, "main.old8");
            File.WriteAllText(script, """
                import "Args"
                a <- Args.GetArgs()
                PrintLine(a.Length.ToStr() + ":" + a[0] + ":" + a[1])
                """);
            var result = RunApp(directory.FullName, ["-f", script, "--", "--gui", "bogus"]);
            Assert.Equal(0, result.ExitCode);
            Assert.Contains("2:--gui:bogus", result.Stdout);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static Process StartApp(string workingDirectory, string[] arguments,
        Dictionary<string, string?>? extraEnvironment)
    {
        var process = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            }
        };
        process.StartInfo.ArgumentList.Add(BuildArtifactLocator.AppAssemblyPath);
        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        if (extraEnvironment is not null)
        {
            foreach (var (key, value) in extraEnvironment)
            {
                process.StartInfo.Environment[key] = value;
            }
        }

        process.Start();
        return process;
    }

    private static async Task<string> ReadUntilUrlAsync(StreamReader stderr, int port)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            var line = await stderr.ReadLineAsync();
            if (line is null)
            {
                throw new InvalidOperationException("进程在输出 Web GUI URL 之前退出");
            }

            if (line.Contains($"127.0.0.1:{port}/?token=", StringComparison.Ordinal))
            {
                return line.Trim();
            }
        }

        throw new TimeoutException("等待 Web GUI URL 超时");
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<ClientWebSocket> ConnectAsync(int port, string token)
    {
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{port}");
        socket.Options.SetRequestHeader("Cookie", $"o8_gui_session={token}");
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), CancellationToken.None);
        return socket;
    }

    private static Task SendAsync(ClientWebSocket socket, string json) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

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

    private static (int ExitCode, string Stdout, string Stderr) RunApp(string workingDirectory, params string[] arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            }
        };
        process.StartInfo.ArgumentList.Add(BuildArtifactLocator.AppAssemblyPath);
        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        process.Start();
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(20_000));
        return (process.ExitCode, stdout, stderr);
    }
}
