using System.Diagnostics;
using System.Text.Json;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// F 批：持久解释会话进程协议（绑定存活、重复定义、异常恢复、标准输入、重置、错误位置）。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "PerformanceSmoke")]
public class SessionProtocolCliTests : IDisposable
{
    private readonly string _tempDir;

    public SessionProtocolCliTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"old8_session_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略清理
        }
    }

    [Fact]
    public async Task Session_PreservesBindingsRecoversAfterErrorSupportsStdinAndReset()
    {
        await using var session = new SessionProcess(_tempDir);
        await session.StartAsync();

        var first = await session.ExecuteAsync("1", "x <- 1\nPrintLine(x)\n");
        Assert.Equal("ok", first.Status);
        Assert.Contains(first.Events, e => e.Kind == "output" && e.Text == "1\n");

        var second = await session.ExecuteAsync("2", "x <- x + 1\nPrintLine(x)\n");
        Assert.Equal("ok", second.Status);
        Assert.Contains(second.Events, e => e.Kind == "output" && e.Text == "2\n");

        var define = await session.ExecuteAsync("3", "func f():int { return 1 }\nPrintLine(f())\n");
        Assert.Equal("ok", define.Status);
        Assert.Contains(define.Events, e => e.Kind == "output" && e.Text == "1\n");

        var duplicate = await session.ExecuteAsync("4", "func f():int { return 2 }\n");
        Assert.Equal("error", duplicate.Status);
        Assert.Contains("已被定义", duplicate.Error);
        var stillAlive = await session.ExecuteAsync("5", "PrintLine(f())\n");
        Assert.Equal("ok", stillAlive.Status);
        Assert.Contains(stillAlive.Events, e => e.Kind == "output" && e.Text == "1\n");

        var failure = await session.ExecuteAsync("6", "Assert.Equal(1, 2)\n");
        Assert.Equal("error", failure.Status);
        Assert.Contains("断言失败", failure.Error);
        var recovered = await session.ExecuteAsync("7", "PrintLine(x)\n");
        Assert.Equal("ok", recovered.Status);
        Assert.Contains(recovered.Events, e => e.Kind == "output" && e.Text == "2\n");

        var offsetFailure = await session.ExecuteAsync(
            "8",
            "PrintLine(unknownVariable)\n",
            source: Path.Combine(_tempDir, "source.old8"),
            lineOffset: 9);
        Assert.Equal("error", offsetFailure.Status);
        Assert.Equal(10, offsetFailure.Line);
        Assert.Equal(Path.Combine(_tempDir, "source.old8"), offsetFailure.Source);

        var reset = await session.ResetAsync("9");
        Assert.Equal("ok", reset.Status);
        Assert.Equal(1, reset.ResetCount);
        var afterReset = await session.ExecuteAsync("10", "PrintLine(x)\n");
        Assert.Equal("error", afterReset.Status);
        Assert.Contains("未定义", afterReset.Error);

        var input = await session.ExecuteWithInputAsync("11", "a <- ReadLine()\nPrintLine(\"in=\" + a)\n", "hello");
        Assert.Equal("ok", input.Status);
        Assert.Contains(input.Events, e => e.Kind == "output" && e.Text == "in=hello\n");

        var exit = await session.SendAsync(new { id = "12", type = "exit" }, "12");
        Assert.Equal("ok", exit.Status);
        Assert.True(await session.WaitForExitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Session_CancelsRunningSnippetAndKeepsSessionAlive()
    {
        await using var session = new SessionProcess(_tempDir);

        var init = await session.ExecuteAsync("1", "x <- 5\nPrintLine(x)\n");
        Assert.Equal("ok", init.Status);

        var (cancel, execute, _) = await session.CancelRunningAsync(
            "2",
            "while true {\n    y <- 1\n}\nPrintLine(\"after\")\n",
            "cancel-2");

        Assert.Equal("ok", cancel.Status);
        Assert.Equal("cancelled", execute.Status);
        Assert.Contains("已取消", execute.Error ?? string.Empty);

        var after = await session.ExecuteAsync("3", "PrintLine(x)\n");
        Assert.Equal("ok", after.Status);
        Assert.Contains(after.Events, e => e.Kind == "output" && e.Text == "5\n");
    }

    [Fact]
    public async Task Session_CancelWhileWaitingForInputKeepsSessionAlive()
    {
        await using var session = new SessionProcess(_tempDir);

        var result = await session.CancelWaitingForInputAsync(
            "1",
            "a <- ReadLine()\nPrintLine(\"after\")\n",
            "cancel-1");
        Assert.True(result.SawInput);
        Assert.Equal("cancelled", result.Execute.Status);
        Assert.Contains("已取消", result.Execute.Error ?? string.Empty);

        var after = await session.ExecuteAsync("2", "PrintLine(\"ok\")\n");
        Assert.Equal("ok", after.Status);
        Assert.Contains(after.Events, e => e.Kind == "output" && e.Text == "ok\n");
    }

    [Fact]
    public async Task Session_QueuesRequestsDuringExecutionAndProcessesAfterCancel()
    {
        await using var session = new SessionProcess(_tempDir);

        var result = await session.QueuePingDuringExecutionAsync(
            "1",
            "while true {\n    y <- 1\n}\n",
            "ping-1",
            "cancel-1");

        Assert.Equal("cancelled", result.Execute.Status);
        Assert.Equal("ok", result.Ping.Status);
        Assert.Equal("ok", result.Cancel.Status);
        Assert.True(
            result.ResultOrder.IndexOf("1") < result.ResultOrder.IndexOf("ping-1"),
            $"queued ping should be processed after running execute: {string.Join(",", result.ResultOrder)}");
    }

    private sealed class SessionResult
    {
        public string Status { get; init; } = "";
        public string? Error { get; init; }
        public int? Line { get; init; }
        public string? Source { get; init; }
        public int? ResetCount { get; init; }
        public List<SessionEventLine> Events { get; init; } = [];
    }

    private sealed record SessionEventLine(string Kind, string? Text, string? Stream, int? Line);

    private sealed class SessionProcess : IAsyncDisposable
    {
        private readonly Process _process;

        public SessionProcess(string workingDirectory)
        {
            var psi = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
                UseShellExecute = false
            };
            psi.ArgumentList.Add(BuildArtifactLocator.AppAssemblyPath);
            psi.ArgumentList.Add("session");
            _process = Process.Start(psi)!;
        }

        public Task StartAsync()
        {
            return Task.CompletedTask;
        }

        public async Task<SessionResult> ExecuteAsync(string id, string code, string? source = null, int lineOffset = 0)
        {
            return await SendAsync(new { id, type = "execute", code, source, lineOffset }, id);
        }

        public async Task<SessionResult> ResetAsync(string id)
        {
            return await SendAsync(new { id, type = "reset" }, id);
        }

        public async Task<SessionResult> ExecuteWithInputAsync(string id, string code, string input)
        {
            await WriteLineAsync(new { id, type = "execute", code });
            var events = new List<SessionEventLine>();
            while (true)
            {
                var line = await ReadLineAsync(TimeSpan.FromSeconds(10));
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                var kind = root.GetProperty("kind").GetString();
                if (kind == "input")
                {
                    await WriteLineAsync(new { id, type = "stdin", data = input });
                    continue;
                }

                events.Add(new SessionEventLine(
                    kind ?? "",
                    root.TryGetProperty("text", out var text) ? text.GetString() : null,
                    root.TryGetProperty("stream", out var stream) ? stream.GetString() : null,
                    root.TryGetProperty("line", out var lineValue) && lineValue.ValueKind == JsonValueKind.Number
                        ? lineValue.GetInt32()
                        : null));
                if (kind == "result" && root.TryGetProperty("id", out var responseId) &&
                    responseId.GetString() == id)
                {
                    return new SessionResult
                    {
                        Status = root.TryGetProperty("status", out var status) ? status.GetString() ?? "" : "",
                        Error = root.TryGetProperty("error", out var error) ? error.GetString() : null,
                        Events = events
                    };
                }
            }
        }

        public async Task<SessionResult> SendAsync(object request, string id)
        {
            await WriteLineAsync(request);
            var events = new List<SessionEventLine>();
            while (true)
            {
                var line = await ReadLineAsync(TimeSpan.FromSeconds(10));
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                var kind = root.GetProperty("kind").GetString();
                if (kind != "result")
                {
                    events.Add(new SessionEventLine(
                        kind ?? "",
                        root.TryGetProperty("text", out var text) ? text.GetString() : null,
                        root.TryGetProperty("stream", out var stream) ? stream.GetString() : null,
                        root.TryGetProperty("line", out var lineValue) && lineValue.ValueKind == JsonValueKind.Number
                            ? lineValue.GetInt32()
                            : null));
                    continue;
                }

                if (root.TryGetProperty("id", out var responseId) && responseId.GetString() != id)
                {
                    continue;
                }

                return new SessionResult
                {
                    Status = root.TryGetProperty("status", out var status) ? status.GetString() ?? "" : "",
                    Error = root.TryGetProperty("error", out var error) ? error.GetString() : null,
                    Line = root.TryGetProperty("line", out var lineNumber) && lineNumber.ValueKind == JsonValueKind.Number
                        ? lineNumber.GetInt32()
                        : null,
                    Source = root.TryGetProperty("source", out var source) ? source.GetString() : null,
                    ResetCount = root.TryGetProperty("resetCount", out var reset) && reset.ValueKind == JsonValueKind.Number
                        ? reset.GetInt32()
                        : null,
                    Events = events
                };
            }
        }

        private async Task WriteLineAsync(object request)
        {
            await _process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request));
            await _process.StandardInput.FlushAsync();
        }

        private async Task<string> ReadLineAsync(TimeSpan timeout)
        {
            var task = _process.StandardOutput.ReadLineAsync();
            var completed = await Task.WhenAny(task, Task.Delay(timeout));
            if (completed != task)
            {
                throw new TimeoutException($"等待会话响应超时。stderr: {await _process.StandardError.ReadToEndAsync()}");
            }

            var line = await task;
            if (line is null)
            {
                throw new InvalidOperationException($"会话进程提前退出。stderr: {await _process.StandardError.ReadToEndAsync()}");
            }

            return line;
        }

        public async Task<(SessionResult Execute, SessionResult Ping, SessionResult Cancel, List<string> ResultOrder)> QueuePingDuringExecutionAsync(
            string executeId,
            string code,
            string pingId,
            string cancelId)
        {
            await WriteLineAsync(new { id = executeId, type = "execute", code });
            await Task.Delay(150);
            await WriteLineAsync(new { id = pingId, type = "ping" });
            await Task.Delay(100);
            await WriteLineAsync(new { id = cancelId, type = "cancel" });

            SessionResult? execute = null, ping = null, cancel = null;
            var order = new List<string>();
            while (execute is null || ping is null || cancel is null)
            {
                var line = await ReadLineAsync(TimeSpan.FromSeconds(10));
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                var kind = root.GetProperty("kind").GetString();
                if (kind != "result")
                {
                    continue;
                }

                var id = root.TryGetProperty("id", out var idValue) ? idValue.GetString() ?? "" : "";
                var status = root.TryGetProperty("status", out var statusValue) ? statusValue.GetString() ?? "" : "";
                var error = root.TryGetProperty("error", out var errorValue) ? errorValue.GetString() : null;
                var result = new SessionResult { Status = status, Error = error };
                order.Add(id);
                if (id == executeId) execute = result;
                else if (id == pingId) ping = result;
                else if (id == cancelId) cancel = result;
            }

            return (execute, ping, cancel, order);
        }

        public async Task<(bool SawInput, SessionResult Execute)> CancelWaitingForInputAsync(
            string executeId,
            string code,
            string cancelId)
        {
            await WriteLineAsync(new { id = executeId, type = "execute", code });
            var events = new List<SessionEventLine>();
            var sawInput = false;
            while (true)
            {
                var line = await ReadLineAsync(TimeSpan.FromSeconds(10));
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                var kind = root.GetProperty("kind").GetString();
                if (kind == "input")
                {
                    sawInput = true;
                    await WriteLineAsync(new { id = cancelId, type = "cancel" });
                    continue;
                }

                if (kind != "result")
                {
                    events.Add(new SessionEventLine(
                        kind ?? "",
                        root.TryGetProperty("text", out var text) ? text.GetString() : null,
                        root.TryGetProperty("stream", out var stream) ? stream.GetString() : null,
                        root.TryGetProperty("line", out var lineValue) && lineValue.ValueKind == JsonValueKind.Number
                            ? lineValue.GetInt32()
                            : null));
                    continue;
                }

                var id = root.TryGetProperty("id", out var idValue) ? idValue.GetString() : null;
                if (id != executeId)
                {
                    continue;
                }

                return (sawInput, new SessionResult
                {
                    Status = root.TryGetProperty("status", out var statusValue) ? statusValue.GetString() ?? "" : "",
                    Error = root.TryGetProperty("error", out var errorValue) ? errorValue.GetString() : null,
                    Events = events
                });
            }
        }

        public async Task<(SessionResult Cancel, SessionResult Execute, List<SessionEventLine> Events)> CancelRunningAsync(
            string executeId,
            string code,
            string cancelId)
        {
            await WriteLineAsync(new { id = executeId, type = "execute", code });
            await Task.Delay(200);
            await WriteLineAsync(new { id = cancelId, type = "cancel" });

            SessionResult? cancel = null;
            SessionResult? execute = null;
            var events = new List<SessionEventLine>();
            while (cancel is null || execute is null)
            {
                var line = await ReadLineAsync(TimeSpan.FromSeconds(10));
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                var kind = root.GetProperty("kind").GetString();
                if (kind != "result")
                {
                    events.Add(new SessionEventLine(
                        kind ?? "",
                        root.TryGetProperty("text", out var text) ? text.GetString() : null,
                        root.TryGetProperty("stream", out var stream) ? stream.GetString() : null,
                        root.TryGetProperty("line", out var lineValue) && lineValue.ValueKind == JsonValueKind.Number
                            ? lineValue.GetInt32()
                            : null));
                    continue;
                }

                var id = root.TryGetProperty("id", out var idValue) ? idValue.GetString() : null;
                var status = root.TryGetProperty("status", out var statusValue) ? statusValue.GetString() ?? "" : "";
                var error = root.TryGetProperty("error", out var errorValue) ? errorValue.GetString() : null;
                if (id == cancelId)
                {
                    cancel = new SessionResult { Status = status, Error = error };
                }
                else if (id == executeId)
                {
                    execute = new SessionResult
                    {
                        Status = status,
                        Error = error,
                        Line = root.TryGetProperty("line", out var lineNumber) && lineNumber.ValueKind == JsonValueKind.Number
                            ? lineNumber.GetInt32()
                            : null,
                        Source = root.TryGetProperty("source", out var source) ? source.GetString() : null,
                        Events = [.. events]
                    };
                }
            }

            return (cancel, execute, events);
        }

        public async Task<bool> WaitForExitAsync(TimeSpan timeout)
        {
            try
            {
                await _process.WaitForExitAsync().WaitAsync(timeout);
                return true;
            }
            catch (TimeoutException)
            {
                return false;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                    await _process.WaitForExitAsync();
                }
            }
            catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) {
                // 忽略清理失败
            }

            _process.Dispose();
        }
    }
}
