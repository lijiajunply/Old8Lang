using Old8Lang.Ide.Core.Testing;

namespace Old8Lang.Tests.Integration.Protocol;

public class TestProtocolTests
{
    [Fact]
    public void ExtractScriptTarget_ReadsOld8OrOlEntry()
    {
        Assert.Equal("tests/test_main.old8", TestProtocol.ExtractScriptTarget("run tests/test_main.old8"));
        Assert.Equal("./tests/a.old8", TestProtocol.ExtractScriptTarget("-f \"./tests/a.old8\" --env dev"));
        Assert.Equal("tests/a.ol", TestProtocol.ExtractScriptTarget("run tests/a.ol"));
        Assert.Null(TestProtocol.ExtractScriptTarget("run $ENTRY"));
        Assert.Null(TestProtocol.ExtractScriptTarget(""));
    }

    [Fact]
    public void BuildRunArguments_IncludesEventsRunIdAndFilters()
    {
        var args = TestProtocol.BuildRunArguments(
            ["tests/test_main.old8:3:18:suite/case"],
            "/tmp/events.jsonl",
            "run-1");

        Assert.Equal(
            ["--test-events", "/tmp/events.jsonl", "--test-run-id", "run-1",
                "--test-filter", "tests/test_main.old8:3:18:suite/case"],
            args);
    }

    [Fact]
    public void ParseEventsAndSummarize_HandleCompleteAndIncompleteRuns()
    {
        var content = string.Join("\n",
            "{\"protocolVersion\":1,\"runId\":\"r\",\"kind\":\"start\",\"file\":\"tests/test_main.old8\"}",
            "{\"protocolVersion\":1,\"runId\":\"r\",\"kind\":\"case\",\"caseId\":\"id\",\"status\":\"passed\",\"durationMs\":3}",
            "not json",
            "{\"protocolVersion\":1,\"runId\":\"r\",\"kind\":\"finish\",\"status\":\"passed\",\"total\":1,\"passed\":1,\"failed\":0}");

        var events = TestProtocol.ParseEvents(content);
        Assert.Equal(3, events.Count);

        var summary = TestProtocol.Summarize(events);
        Assert.True(summary.Complete);
        Assert.Equal("passed", summary.Status);
        Assert.Equal(1, summary.Total);
        Assert.Equal(1, summary.Passed);

        var incomplete = TestProtocol.Summarize(events.Take(2).ToList());
        Assert.False(incomplete.Complete);
        Assert.Equal("incomplete", incomplete.Status);
        Assert.Equal(1, incomplete.Total);

        Assert.Equal("失败", TestProtocol.StripAnsi("\u001b[31m失败\u001b[0m"));
    }
}
