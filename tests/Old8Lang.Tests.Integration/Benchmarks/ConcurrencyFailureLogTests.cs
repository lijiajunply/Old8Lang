using System.Text;
using Old8Lang.Benchmarks.Benchmarks.CrossMode;
using Old8Lang.Concurrency;

namespace Old8Lang.Tests.Integration.Benchmarks;

/// <summary>并发失败诊断：走真实循环并注入合成测量，不启动真实并发负载。</summary>
public class ConcurrencyFailureLogTests
{
    private const string Label = "ResourceManager.Channel";

    private static string[] Lines(StringWriter writer) =>
        writer.ToString().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void BatchFailures_AreLoggedAndLaterCasesContinue()
    {
        ConcurrencyCase[] cases = [new("Strong", 2, 50), new("Strong", 4, 25), new("Weak", 8, 10)];
        var visited = new List<int>();
        using var stdout = new StringWriter();
        using var outputScope = ExecutionOutput.PushOut(stdout);
        var report = new StringBuilder();
        using var errors = new StringWriter();

        var success = Phase5WorkloadRunner.RunConcurrencyCases(
            report,
            cases,
            item =>
            {
                visited.Add(item.Workers);
                return item.Workers switch
                {
                    2 => throw new MessageCountMismatchException(item.TotalMessages, 97),
                    4 => throw new TimeoutException("worker|stalled"),
                    _ => "| Weak | synthetic PASS |"
                };
            },
            errors);

        Assert.False(success);
        Assert.Equal([2, 4, 8], visited);
        Assert.Equal(
            [
                "| Strong | 2P+2C | 100 | - | - | - | - | - | - | FAIL: 并发消息丢失: 期望 100, 实际 97 |",
                "| Strong | 4P+4C | 100 | - | - | - | - | - | - | FAIL: worker/stalled |",
                "| Weak | synthetic PASS |"
            ],
            report.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(
            [
                "[Phase5][FAIL] stage=batch-scaling label=Strong workers=2 expected=100 actual=97 type=MessageCountMismatchException reason=并发消息丢失: 期望 100, 实际 97",
                "[Phase5][FAIL] stage=batch-scaling label=Strong workers=4 expected=100 actual=n/a type=TimeoutException reason=worker|stalled"
            ],
            Lines(errors));
        Assert.Equal(Lines(errors), Lines(stdout).Where(static line => line.StartsWith("[Phase5][FAIL]", StringComparison.Ordinal)));
    }

    [Fact]
    public void BatchSuccess_WritesNothingToErrorLog()
    {
        using var errors = new StringWriter();

        var success = Phase5WorkloadRunner.RunConcurrencyCases(
            new StringBuilder(), [new("Strong", 1, 1)], static _ => "| ok |", errors);

        Assert.True(success);
        Assert.Equal(string.Empty, errors.ToString());
    }

    [Fact]
    public void LatencyMismatch_IsLoggedWithSameCountsAsReport_AndChannelReleased()
    {
        var report = new StringBuilder();
        using var errors = new StringWriter();
        var channelId = 0;

        var success = Phase5WorkloadRunner.RunSingleMessageLatencyProbe(
            report, Label, workers: 2, itemsPerWorker: 5,
            (id, _, _) =>
            {
                channelId = id;
                return new MessageLatencySample(9, new double[10], 1);
            },
            errors);

        Assert.False(success);
        Assert.Equal($"| {Label} | 2P+2C | 9 | - | - | - | - | FAIL (9/10) |", report.ToString().TrimEnd());
        Assert.Equal(
            $"[Phase5][FAIL] stage=message-latency label={Label} workers=2 expected=10 actual=9 type=CountMismatch reason=FAIL (9/10)",
            Assert.Single(Lines(errors)));
        AssertChannelReleased(channelId);
    }

    [Fact]
    public void LatencyException_IsLoggedWithInnerReasons_AndChannelReleased()
    {
        var report = new StringBuilder();
        using var errors = new StringWriter();
        var channelId = 0;

        var success = Phase5WorkloadRunner.RunSingleMessageLatencyProbe(
            report, Label, workers: 4, itemsPerWorker: 5,
            (id, _, _) =>
            {
                channelId = id;
                throw new AggregateException(
                    new InvalidOperationException("first"),
                    new InvalidOperationException("second"),
                    new InvalidOperationException("third"),
                    new InvalidOperationException("fourth"));
            },
            errors);

        Assert.False(success);
        Assert.StartsWith($"| {Label} | 4P+4C | 0 | - | - | - | - | FAIL: ", report.ToString(), StringComparison.Ordinal);
        Assert.Equal(
            $"[Phase5][FAIL] stage=message-latency label={Label} workers=4 expected=20 actual=n/a type=AggregateException " +
            "reason=InvalidOperationException: first; InvalidOperationException: second; InvalidOperationException: third (+1)",
            Assert.Single(Lines(errors)));
        AssertChannelReleased(channelId);
    }

    [Fact]
    public void FatalException_IsNotSwallowed_AndChannelReleased()
    {
        using var errors = new StringWriter();
        var channelId = 0;

        Assert.Throws<OutOfMemoryException>(() => Phase5WorkloadRunner.RunConcurrencyCases(
            new StringBuilder(), [new("Strong", 1, 1)], static _ => throw new OutOfMemoryException(), errors));
        Assert.Throws<OutOfMemoryException>(() => Phase5WorkloadRunner.RunSingleMessageLatencyProbe(
            new StringBuilder(), Label, 1, 1,
            (id, _, _) =>
            {
                channelId = id;
                throw new OutOfMemoryException();
            },
            errors));

        Assert.Equal(string.Empty, errors.ToString());
        AssertChannelReleased(channelId);
    }

    [Theory]
    [InlineData("password=hunter2 rejected", "password=*** rejected")]
    [InlineData("Authorization: Bearer abc.def failed", "Authorization=*** failed")]
    [InlineData("Authorization: Token synthetic.value failed", "Authorization=*** failed")]
    [InlineData("open /home/synthetic user/work/c.dll failed", "open <path>/c.dll failed")]
    [InlineData("sent Bearer abc.def", "sent Bearer ***")]
    [InlineData("GET https://user:pw@example.test/x", "GET https://***@example.test/x")]
    [InlineData(@"missing C:\Users\Some One\work\a.dll here", "missing <path>/a.dll here")]
    [InlineData(@"Could not find '/home/some one/work/b.dll'.", "Could not find '<path>/b.dll'.")]
    [InlineData("open /home/me/c.dll failed", "open <path>/c.dll failed")]
    [InlineData("line1\r\nline2\tend", "line1 line2 end")]
    [InlineData("boom\n   at Foo.Bar() in /src/x.cs:line 3\n   at Baz()", "boom")]
    [InlineData("ratio 9/10", "ratio 9/10")]
    public void Reason_IsSingleLineWithoutCredentialsPathsOrStack(string message, string expected)
    {
        Assert.Equal(expected, Phase5FailureLog.Sanitize(message));
    }

    [Fact]
    public void Reason_IsLengthLimited()
    {
        var text = Phase5FailureLog.Sanitize(new string('x', 5_000));

        Assert.Equal(new string('x', Phase5FailureLog.MaxReasonLength - 3) + "...", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WriterFailure_DoesNotDuplicateRowsOrStopCases(bool failOnFlush)
    {
        var report = new StringBuilder();
        var visited = new List<int>();
        using var broken = new FaultingWriter(failOnFlush);
        using var stdout = new StringWriter();
        var success = Phase5WorkloadRunner.RunConcurrencyCases(report,
            [new("Strong", 1, 10), new("Weak", 2, 10)], item =>
            {
                visited.Add(item.Workers);
                if (item.Workers == 1) throw new InvalidOperationException("synthetic primary");
                return "| synthetic PASS |";
            }, broken, stdout);

        Assert.False(success);
        Assert.Equal([1, 2], visited);
        Assert.Equal(2, report.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains("FAIL: synthetic primary", report.ToString(), StringComparison.Ordinal);
        Assert.Contains("| synthetic PASS |", report.ToString(), StringComparison.Ordinal);
        Assert.Single(Lines(stdout), static line => line.Contains("[FAIL]", StringComparison.Ordinal));
        var reportWritten = false;
        Assert.True(Phase5WorkloadRunner.TryWriteConcurrencyReport(() => reportWritten = true, broken, stdout));
        Assert.True(reportWritten);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LatencyWriterFailure_PreservesPrimaryResultAndCleanup(bool throwsMeasurement)
    {
        using var broken = new FaultingWriter(true);
        var report = new StringBuilder();
        var channel = 0;
        var success = Phase5WorkloadRunner.RunSingleMessageLatencyProbe(report, Label, 1, 10, (id, _, _) =>
        {
            channel = id;
            if (throwsMeasurement) throw new InvalidOperationException("synthetic primary");
            return new MessageLatencySample(9, new double[10], 1);
        }, broken, broken);

        Assert.False(success);
        Assert.Single(report.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains(throwsMeasurement ? "synthetic primary" : "FAIL (9/10)", report.ToString(), StringComparison.Ordinal);
        AssertChannelReleased(channel);
    }

    [Fact]
    public void FormattingFailure_UsesSafeFallback_AndReportWriterFailureReturnsFalse()
    {
        Assert.Equal("Failure reason unavailable", Phase5FailureLog.Reason(new BrokenMessageException()));
        var observedLength = 0;
        var reason = Phase5FailureLog.Sanitize(new string('x', 100_000), text =>
        {
            observedLength = text.Length;
            throw new System.Text.RegularExpressions.RegexMatchTimeoutException();
        });
        Assert.Equal(8192, observedLength);
        Assert.Equal("Failure reason unavailable", reason);
        using var stdout = new StringWriter();
        using var errors = new FaultingWriter(false);
        Assert.False(Phase5WorkloadRunner.TryWriteConcurrencyReport(
            static () => throw new IOException("synthetic report failure"), errors, stdout));
        Assert.Contains("stage=report", Assert.Single(Lines(stdout)), StringComparison.Ordinal);
        Assert.Contains("reason=synthetic report failure", stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void StdoutAndReport_ShareBoundedSanitizedReasonBeforeMarkdownEscaping()
    {
        using var stdout = new StringWriter();
        using var errors = new StringWriter();
        using var scope = ExecutionOutput.PushOut(stdout);
        const string message = "Authorization: Token synthetic.value open /home/synthetic user/work/a.dll | failed\n";
        var report = new StringBuilder();
        Assert.False(Phase5WorkloadRunner.RunConcurrencyCases(report, [new("Strong", 1, 1)],
            _ => throw new InvalidOperationException(message + new string('x', 5000)), errors));
        var reason = Phase5FailureLog.Sanitize(message + new string('x', 5000));
        Assert.Contains("reason=" + reason, stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("FAIL: " + Phase5FailureLog.Markdown(reason), report.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic.value", stdout.ToString() + report, StringComparison.Ordinal);
        Assert.DoesNotContain("/home/", stdout.ToString() + report, StringComparison.Ordinal);
        Assert.Equal(512, reason.Length);
        Assert.Single(report.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    private sealed class FaultingWriter(bool failOnFlush) : StringWriter
    {
        public override void WriteLine(string? value)
        {
            if (!failOnFlush) throw new IOException("synthetic writer failure");
            base.WriteLine(value);
        }

        public override void Flush()
        {
            if (failOnFlush) throw new IOException("synthetic flush failure");
        }
    }

    private sealed class BrokenMessageException : Exception
    {
        public override string Message => throw new InvalidOperationException("synthetic formatting failure");
    }

    private static void AssertChannelReleased(int channelId)
    {
        Assert.NotEqual(0, channelId);
        Assert.Throws<ArgumentException>(() => ResourceManager.SendChannel(channelId, 1));
    }
}
