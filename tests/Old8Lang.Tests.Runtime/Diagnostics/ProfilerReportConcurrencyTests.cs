using System.Globalization;
using System.Text.Json;
using Old8Lang.Profiler;
using Old8Lang.Tests.Shared.IO;

namespace Old8Lang.Tests.Runtime.Diagnostics;

[Trait("Category", "Performance")]
public class ProfilerReportConcurrencyTests
{
    private static readonly TimeSpan TimeoutLimit = TimeSpan.FromSeconds(15);

    [Theory]
    [InlineData(ReportFormat.Text, false)]
    [InlineData(ReportFormat.Text, true)]
    [InlineData(ReportFormat.Json, false)]
    [InlineData(ReportFormat.Json, true)]
    [InlineData(ReportFormat.Csv, false)]
    [InlineData(ReportFormat.Csv, true)]
    [InlineData(ReportFormat.Markdown, false)]
    [InlineData(ReportFormat.Markdown, true)]
    public async Task ActiveReport_UsesOneSnapshotWhileCollectorKeepsWriting(ReportFormat format, bool save)
    {
        using var directory = new TemporaryDirectory();
        using var manager = new ProfilerManager();
        var id = manager.StartProfiling("active", "input.old8", "vm");
        var session = Assert.IsType<ProfilingSession>(manager.CurrentSession);
        // 在启动并发写入前预置慢调用，确保分析器会格式化瓶颈描述。
        session.RecordFunctionExecution("original", 250, "input.old8", 7);
        var analyzing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var written = new ManualResetEventSlim();
        var report = Task.Run(async () =>
        {
            CultureInfo.CurrentCulture = new AnalysisCulture(() =>
            {
                analyzing.SetResult();
                if (!written.Wait(TimeoutLimit))
                    throw new TimeoutException("报告分析期间采集器未完成写入");
            });
            if (!save) return manager.GenerateReport(format);
            var path = directory.Combine("report");
            await manager.SaveReportAsync(path, format);
            return await File.ReadAllTextAsync(path);
        });

        try
        {
            await Task.WhenAny(analyzing.Task, report).WaitAsync(TimeoutLimit);
            if (analyzing.Task.IsCompletedSuccessfully)
            {
                manager.RecordFunctionStart("original");
                manager.RecordFunctionEnd("original");
                manager.RecordFunctionStart("addedDuringAnalysis");
                manager.RecordFunctionEnd("addedDuringAnalysis");
            }
        }
        finally
        {
            written.Set();
        }

        var text = await report.WaitAsync(TimeoutLimit);
        Assert.Equal(TaskStatus.RanToCompletion, analyzing.Task.Status);
        Assert.DoesNotContain("addedDuringAnalysis", text);
        Assert.Contains("original", text);
        switch (format)
        {
            case ReportFormat.Text:
                Assert.Contains("进行中", text);
                Assert.Contains("original - 250.00ms (1 calls)", text);
                break;
            case ReportFormat.Markdown:
                Assert.Contains("| `original` | `250.00ms` | `1` | `250.00ms` |", text);
                break;
            case ReportFormat.Csv:
                Assert.Contains("original,1,250.00,250.00,250.00,250.00,input.old8,7", text);
                break;
            case ReportFormat.Json:
                using (var json = JsonDocument.Parse(text))
                {
                    var root = json.RootElement;
                    Assert.Equal(id, root.GetProperty("session").GetProperty("id").GetGuid());
                    Assert.Equal(JsonValueKind.Null, root.GetProperty("session").GetProperty("endTime").ValueKind);
                    Assert.Equal(1, root.GetProperty("summary").GetProperty("totalFunctionCalls").GetInt32());
                    var function = Assert.Single(root.GetProperty("functions").EnumerateArray());
                    Assert.Equal(1, function.GetProperty("callCount").GetInt32());
                    Assert.Equal(250d, function.GetProperty("totalTimeMs").GetDouble());
                }
                break;
        }

        Assert.Same(session, manager.CurrentSession);
        Assert.Contains("addedDuringAnalysis", manager.GenerateReport(format));
        var stopped = manager.StopProfiling().Session;
        Assert.Equal(2L, stopped.FunctionStats["original"].CallCount);
        Assert.Equal(1L, stopped.FunctionStats["addedDuringAnalysis"].CallCount);
        Assert.Contains(stopped.DataPoints, point => point.Name == "ProfilingStopped");
        Assert.NotEmpty(stopped.MemoryHistory);
    }

    [Fact]
    public async Task RepeatedReports_ObserveTimerProgressAndConsistentStatus()
    {
        using var manager = new ProfilerManager();
        manager.StartProfiling("timer");
        manager.RecordFunctionStart("sample");
        manager.RecordFunctionEnd("sample");
        var initial = Assert.IsType<int>(manager.GetSessionStatus()["memorySnapshotCount"]);
        using var deadline = new CancellationTokenSource(TimeoutLimit);
        for (var i = 0; i < 32; i++)
        {
            Assert.Contains("`sample`", manager.GenerateReport(ReportFormat.Markdown));
            Assert.Contains("平均内存使用", manager.GenerateReport());
            var status = manager.GetSessionStatus();
            Assert.Equal(status["memorySnapshotCount"], status["collector_MemorySnapshotsCollected"]);
            Assert.Equal(status["dataPointCount"], status["collector_DataPointsCollected"]);
            if (i == 15)
            {
                // 等到真实定时采样推进，再继续生成报告。
                while (Assert.IsType<int>(manager.GetSessionStatus()["memorySnapshotCount"]) <= initial)
                    await Task.Delay(10, deadline.Token);
            }
        }
        Assert.Equal("timer", manager.StopProfiling().Session.Name);
    }

    [Fact]
    public void CaptureSession_DetachesNestedSamplesAndTags()
    {
        using var manager = new ProfilerManager();
        var id = manager.StartProfiling("snapshot", "input.old8", "vm");
        var live = Assert.IsType<ProfilingSession>(manager.CurrentSession);
        live.Tags["mode"] = "active";
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["stage"] = "first" };
        manager.RecordCustomData("custom", 42, "ms", tags);
        manager.RecordFunctionStart("original");
        manager.RecordFunctionEnd("original", "input.old8", 7);

        // 报告不输出原始采样和标签，直接检查内部快照，避免为测试扩大公共 API。
        var capture = typeof(ProfilerManager).GetMethod("CaptureSession",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var snapshot = Assert.IsType<ProfilingSession>(capture?.Invoke(manager, null));
        var duration = snapshot.DurationMs;
        manager.RecordFunctionStart("original");
        manager.RecordFunctionEnd("original");
        tags.Clear();
        var stopped = manager.StopProfiling().Session;
        stopped.Tags.Clear();
        var point = Assert.Single(stopped.DataPoints, p => p.Name == "custom");
        Assert.Equal("first", point.Tags["STAGE"]);
        point.Tags.Clear();

        Assert.Equal(id, snapshot.SessionId);
        Assert.Null(snapshot.EndTime);
        Assert.Equal(duration, snapshot.DurationMs);
        Assert.Equal("active", snapshot.Tags["mode"]);
        Assert.NotSame(stopped.MemoryHistory, snapshot.MemoryHistory);
        Assert.NotSame(stopped.MemoryHistory[0], snapshot.MemoryHistory[0]);
        Assert.Single(snapshot.FunctionStats["original"].ExecutionTimes);
        Assert.Equal(7, snapshot.FunctionStats["original"].LineNumber);
        var saved = Assert.Single(snapshot.DataPoints, p => p.Name == "custom");
        Assert.Equal("first", saved.Tags["STAGE"]);
        Assert.Equal(42d, saved.Value);
        Assert.Equal(PerformanceCounterType.ExecutionTime, saved.Type);
        Assert.DoesNotContain(snapshot.DataPoints, p => p.Name == "ProfilingStopped");
    }

    [Fact]
    public async Task Html_RemainsUnsupportedForBothEntryPoints()
    {
        using var directory = new TemporaryDirectory();
        using var manager = new ProfilerManager();
        manager.StartProfiling();
        var path = directory.Combine("report.html");
        Assert.Throws<ArgumentException>(() => manager.GenerateReport(ReportFormat.Html));
        await Assert.ThrowsAsync<ArgumentException>(() => manager.SaveReportAsync(path, ReportFormat.Html));
        Assert.Empty(Directory.GetFiles(directory.Path));
    }

    // 仅在报告任务首次格式化数字时交出控制权，写入完成后再继续分析和渲染。
    private sealed class AnalysisCulture(Action onAnalysis) : CultureInfo("en-US")
    {
        private Action? _onAnalysis = onAnalysis;

        public override NumberFormatInfo NumberFormat
        {
            get
            {
                Interlocked.Exchange(ref _onAnalysis, null)?.Invoke();
                return base.NumberFormat;
            }
            set => base.NumberFormat = value;
        }
    }
}
