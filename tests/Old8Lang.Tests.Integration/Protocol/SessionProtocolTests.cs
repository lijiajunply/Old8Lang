using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Sessions;

namespace Old8Lang.Tests.Integration.Protocol;

[Trait("Category", "PerformanceSmoke")]
public class SessionProtocolTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"old8_session_client_{Guid.NewGuid():N}");

    public SessionProtocolTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略清理
        }
    }

    [Fact]
    public void StatementExtraction_HandlesBlocksIncompleteAndSelection()
    {
        var source = "x <- 1\nif true {\n    y <- 2\n}\nz <- 3\n";

        var first = SessionProtocol.ExtractStatementAtOffset(source, source.IndexOf("x <- 1", StringComparison.Ordinal));
        Assert.NotNull(first);
        Assert.Equal("x <- 1", first.Code);
        Assert.Equal(0, first.StartLine);
        Assert.True(first.Complete);

        var block = SessionProtocol.ExtractStatementAtOffset(source, source.IndexOf("y <- 2", StringComparison.Ordinal));
        Assert.NotNull(block);
        Assert.True(block.Complete);
        Assert.StartsWith("if true {", block.Code);
        Assert.Contains("y <- 2", block.Code);
        Assert.Equal(1, block.StartLine);

        var incompleteSource = "if true {\n    x <- 1\n";
        var incomplete = SessionProtocol.ExtractStatementAtOffset(
            incompleteSource,
            incompleteSource.IndexOf("x <- 1", StringComparison.Ordinal));
        Assert.NotNull(incomplete);
        Assert.False(incomplete.Complete);
        Assert.Contains("未闭合", incomplete.Reason);

        Assert.Null(SessionProtocol.ExtractStatementAtOffset("   \n", 0));

        var selection = SessionProtocol.ExtractSelectionStatement("PrintLine(1)", 4);
        Assert.True(selection.Complete);
        Assert.Equal(4, selection.StartLine);
        Assert.False(SessionProtocol.ExtractSelectionStatement("func f() {", 0).Complete);
    }

    [Fact]
    public void ParseEventLine_AcceptsValidAndRejectsInvalid()
    {
        var parsed = SessionProtocol.ParseEventLine(
            "{\"protocolVersion\":1,\"kind\":\"result\",\"id\":\"e1\",\"status\":\"ok\"}");
        Assert.NotNull(parsed);
        Assert.Equal("result", parsed.Kind);
        Assert.Equal("ok", parsed.Status);
        Assert.Equal("e1", parsed.Id);

        Assert.Null(SessionProtocol.ParseEventLine("not json"));
        Assert.Null(SessionProtocol.ParseEventLine("{\"kind\":\"result\"}"));
    }

    [Fact]
    public async Task Client_CancelKeepsSessionAndBindings()
    {
        var outputs = new List<string>();
        using var client = new InterpreterSessionClient(
            new ToolPathsResolver(),
            _tempDir,
            null,
            eventData =>
            {
                if (eventData.Kind == "output" && eventData.Text is not null)
                {
                    outputs.Add(eventData.Text);
                }
            },
            _ => { },
            _ => string.Empty,
            (_, _) => { });

        var init = await client.ExecuteAsync("x <- 7\n", null, 0);
        Assert.Equal("ok", init.Status);

        var running = client.ExecuteAsync("while true {\n    y <- 1\n}\n", null, 0);
        await Task.Delay(150);
        Assert.True(client.IsExecuting);
        var cancel = await client.CancelAsync();
        var cancelled = await running;
        Assert.Equal("ok", cancel.Status);
        Assert.Equal("cancelled", cancelled.Status);

        var after = await client.ExecuteAsync("PrintLine(x)\n", null, 0);
        Assert.Equal("ok", after.Status);
        await Task.Delay(50);
        Assert.Contains("7\n", outputs);
    }

    [Fact]
    public async Task Client_PreservesStateSupportsInputResetAndDispose()
    {
        var outputs = new List<string>();
        var exits = new List<(string Reason, bool Expected)>();
        var stderr = new List<string>();
        using var client = new InterpreterSessionClient(
            new ToolPathsResolver(),
            _tempDir,
            null,
            eventData =>
            {
                if (eventData.Kind == "output" && eventData.Text is not null)
                {
                    outputs.Add(eventData.Text);
                }
            },
            text => stderr.Add(text),
            _ => "hello",
            (reason, expected) => exits.Add((reason, expected)));

        var first = await client.ExecuteAsync("x <- 1\nPrintLine(x)\n", null, 0);
        Assert.Equal("ok", first.Status);
        var second = await client.ExecuteAsync("x <- x + 1\nPrintLine(x)\n", null, 0);
        Assert.Equal("ok", second.Status);
        var input = await client.ExecuteAsync("a <- ReadLine()\nPrintLine(\"in=\" + a)\n", null, 0);
        Assert.Equal("ok", input.Status);
        var reset = await client.ResetAsync();
        Assert.Equal("ok", reset.Status);
        Assert.Equal(1, reset.ResetCount);
        var afterReset = await client.ExecuteAsync("PrintLine(x)\n", null, 0);
        Assert.Equal("error", afterReset.Status);

        await Task.Delay(50);
        Assert.Contains("1\n", outputs);
        Assert.Contains("2\n", outputs);
        Assert.Contains("in=hello\n", outputs);
        Assert.Empty(stderr);

        // ReSharper disable once DisposeOnUsingVariable // 由 using 统一释放，闭包仅在释放前使用该对象
        client.Dispose();
        await Task.Delay(100);
        Assert.Contains(exits, entry => entry.Expected);
    }
}
