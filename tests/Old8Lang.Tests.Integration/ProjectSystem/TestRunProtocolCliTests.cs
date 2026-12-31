using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// E 批：显式测试运行的筛选、独立事件通道与完成状态。
/// </summary>
[Collection("Sequential")]
public class TestRunProtocolCliTests : IDisposable
{
    private readonly string _tempDir;

    public TestRunProtocolCliTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"old8_test_proto_{Guid.NewGuid():N}");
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

    private string CreateProject()
    {
        var project = Path.Combine(_tempDir, "项目 A");
        Directory.CreateDirectory(Path.Combine(project, "src"));
        Directory.CreateDirectory(Path.Combine(project, "tests"));
        File.WriteAllText(Path.Combine(project, "o8package.json"), """
            {
              "projectName": "demo",
              "version": "1.0.0",
              "main": "src/calculator.old8",
              "scripts": { "test": "run tests/test_main.old8" },
              "old8lang": { "runtime": "interpreter" }
            }
            """);
        File.WriteAllText(Path.Combine(project, "src", "calculator.old8"), """
            func Add(a:int, b:int):int {
                return a + b
            }
            """);
        File.WriteAllText(Path.Combine(project, "tests", "test_main.old8"), """
            import "../src/calculator.old8"

            TestRunner.Clear()

            TestRunner.Describe("calculator", () -> {
                TestRunner.It("adds positive numbers", () -> {
                    Assert.Equal(5, Add(2, 3))
                })
                TestRunner.It("adds with zero", () -> {
                    Assert.Equal(7, Add(7, 0))
                })
            })

            results <- TestRunner.RunAll()
            TestRunner.PrintSummary(results)
            stats <- TestRunner.GetStatistics(results)
            Assert.Greater(stats["total"], 0)
            Assert.Equal(0, stats["failed"])
            """);
        return project;
    }

    [Fact]
    public void RunTest_WithFilter_EmitsVersionedEventsOnSeparateChannel()
    {
        var project = CreateProject();
        var eventsPath = Path.Combine(_tempDir, "events.jsonl");

        var result = RunApp(project, "run", "test", "--test-filter", "calculator/adds with zero",
            "--test-events", eventsPath, "--test-run-id", "run-42");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("总测试数: 1", result.Stdout);
        var events = ReadEvents(eventsPath);
        Assert.Equal(3, events.Count);
        Assert.All(events, e => Assert.Equal(1, e.GetProperty("protocolVersion").GetInt32()));
        Assert.All(events, e => Assert.Equal("run-42", e.GetProperty("runId").GetString()));
        Assert.Equal("start", events[0].GetProperty("kind").GetString());

        var caseEvent = events[1];
        Assert.Equal("case", caseEvent.GetProperty("kind").GetString());
        Assert.Equal("calculator", caseEvent.GetProperty("suite").GetString());
        Assert.Equal("adds with zero", caseEvent.GetProperty("case").GetString());
        Assert.Equal("passed", caseEvent.GetProperty("status").GetString());
        Assert.Equal("tests/test_main.old8", caseEvent.GetProperty("file").GetString());
        Assert.True(caseEvent.GetProperty("line").GetInt32() > 0);
        Assert.False(caseEvent.GetProperty("runtimeDiscovered").GetBoolean());
        Assert.StartsWith("tests/test_main.old8:", caseEvent.GetProperty("caseId").GetString());

        var finish = events[2];
        Assert.Equal("finish", finish.GetProperty("kind").GetString());
        Assert.Equal("passed", finish.GetProperty("status").GetString());
        Assert.Equal(1, finish.GetProperty("total").GetInt32());
        Assert.Equal(1, finish.GetProperty("passed").GetInt32());
        Assert.Equal(0, finish.GetProperty("failed").GetInt32());
    }

    [Fact]
    public void RunTest_ZeroMatch_ReportsNoMatchAndExitsNonZero()
    {
        var project = CreateProject();
        var eventsPath = Path.Combine(_tempDir, "zero.jsonl");

        var result = RunApp(project, "run", "test", "--test-filter", "calculator/does not exist",
            "--test-events", eventsPath);

        Assert.NotEqual(0, result.ExitCode);
        var events = ReadEvents(eventsPath);
        var finish = events.Last();
        Assert.Equal("finish", finish.GetProperty("kind").GetString());
        Assert.Equal("no-match", finish.GetProperty("status").GetString());
        Assert.Equal(0, finish.GetProperty("total").GetInt32());
        Assert.DoesNotContain(events, e => e.GetProperty("kind").GetString() == "case");
    }

    [Fact]
    public void RunTest_FailedCase_ReportsErrorAndExitCode()
    {
        var project = CreateProject();
        var failPath = Path.Combine(project, "tests", "fail_test.old8");
        File.WriteAllText(failPath, """
            TestRunner.Clear()
            TestRunner.Describe("suite", () -> {
                TestRunner.It("fails", () -> {
                    Assert.Equal(1, 2)
                })
            })
            TestRunner.RunAllWithReport()
            """);
        var eventsPath = Path.Combine(_tempDir, "fail.jsonl");

        var result = RunApp(project, "run", "tests/fail_test.old8", "--test-events", eventsPath);

        Assert.NotEqual(0, result.ExitCode);
        var events = ReadEvents(eventsPath);
        var caseEvent = Assert.Single(events, e => e.GetProperty("kind").GetString() == "case");
        Assert.Equal("failed", caseEvent.GetProperty("status").GetString());
        Assert.Contains("断言失败", caseEvent.GetProperty("error").GetString());
        var finish = events.Last();
        Assert.Equal("finish", finish.GetProperty("kind").GetString());
        Assert.Equal("failed", finish.GetProperty("status").GetString());
        Assert.Equal(1, finish.GetProperty("failed").GetInt32());
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public void RunTest_AsyncCaseFailsAfterAwait_ReportsFailureDurationAndExitCode(string mode)
    {
        var project = CreateProject();
        File.WriteAllText(Path.Combine(project, "tests", "async_test.old8"), """
            TestRunner.Clear()
            TestRunner.Describe("suite", () -> {
                TestRunner.It("fails later", async () -> {
                    await Task.Delay(60)
                    Assert.Equal(1, 2)
                })
            })
            TestRunner.RunAllWithReport()
            """);
        var eventsPath = Path.Combine(_tempDir, $"async{mode}.jsonl");

        var result = RunApp(project, mode, "tests/async_test.old8", "--test-events", eventsPath);

        Assert.NotEqual(0, result.ExitCode);
        var events = ReadEvents(eventsPath);
        var caseEvent = Assert.Single(events, e => e.GetProperty("kind").GetString() == "case");
        Assert.Equal("failed", caseEvent.GetProperty("status").GetString());
        Assert.Contains("断言失败", caseEvent.GetProperty("error").GetString());
        Assert.True(caseEvent.GetProperty("durationMs").GetInt64() >= 50, "耗时应包含等待时间");
        Assert.Equal(1, events.Last().GetProperty("failed").GetInt32());
    }

    private const string EachScript = """
        TestRunner.Describe("math", () -> {
            TestRunner.Each("adds", [[1, 2, 3], (2, 2, 5), {4, 4, 8}], (a, b, sum) -> {
                Assert.Equal(sum, a + b)
            })
            TestRunner.It("plain", () -> { })
        })
        TestRunner.RunAll()
        """;
    private static readonly string[] counterAttributes = [ "tests", "failures", "errors" ];

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public void Each_EmitsStableDataIds_AndFiltersDeclarationOrSingleData(string mode)
    {
        const string declaration = "tests/each_test.old8:2:20:math/adds";
        var project = CreateProject();
        File.WriteAllText(Path.Combine(project, "tests", "each_test.old8"), EachScript);

        var all = RunEach(project, mode);
        Assert.NotEqual(0, all.ExitCode);
        Assert.Equal(
            [$"{declaration}#1 passed", $"{declaration}#2 failed", $"{declaration}#3 passed", "tests/each_test.old8:5:18:math/plain passed"],
            all.Cases.Select(e => $"{e.GetProperty("caseId").GetString()} {e.GetProperty("status").GetString()}"));
        Assert.Equal(["adds #1 [1, 2, 3]", "adds #2 (2, 2, 5)", "adds #3 [4, 4, 8]", "plain"],
            all.Cases.Select(e => e.GetProperty("case").GetString()));
        Assert.All(all.Cases.Take(3), e =>
        {
            Assert.Equal(declaration, e.GetProperty("parentCaseId").GetString());
            Assert.True(e.GetProperty("runtimeDiscovered").GetBoolean());
            Assert.Equal(2, e.GetProperty("line").GetInt32());
        });
        Assert.False(all.Cases[3].TryGetProperty("parentCaseId", out _), "普通用例的事件字段应与之前相同");

        Assert.Equal(3, RunEach(project, mode, declaration).Cases.Count);
        Assert.Equal(3, RunEach(project, mode, "math/adds").Cases.Count);
        foreach (var filter in new[] { $"{declaration}#3", "math/adds#3" })
        {
            var single = RunEach(project, mode, filter);
            Assert.Equal(0, single.ExitCode);
            Assert.Equal($"{declaration}#3", Assert.Single(single.Cases).GetProperty("caseId").GetString());
        }

        var missing = RunEach(project, mode, "math/adds#4");
        Assert.NotEqual(0, missing.ExitCode);
        Assert.Empty(missing.Cases);
    }

    private (int ExitCode, List<JsonElement> Cases) RunEach(string project, string mode, string? filter = null)
    {
        var eventsPath = Path.Combine(_tempDir, "each.jsonl");
        string[] filterArgs = filter is null ? [] : ["--test-filter", filter];
        var result = RunApp(project, [mode, "tests/each_test.old8", "--test-events", eventsPath, .. filterArgs]);
        return (result.ExitCode,
            [.. ReadEvents(eventsPath).Where(e => e.GetProperty("kind").GetString() == "case")]);
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public void JUnitReport_CoversFailureCrashAndNoMatch(string mode)
    {
        var project = CreateProject();
        File.WriteAllText(Path.Combine(project, "tests", "each_test.old8"), EachScript);
        File.WriteAllText(Path.Combine(project, "tests", "crash_test.old8"), EachScript + "\nthrow \"after tests\"");
        File.WriteAllText(Path.Combine(project, "tests", "broken_test.old8"), "x <- (");
        var reportPath = Path.Combine(_tempDir, "报告", "result.xml");

        var failed = RunApp(project, mode, "tests/each_test.old8", "--test-junit", reportPath);
        Assert.NotEqual(0, failed.ExitCode);
        var report = XDocument.Load(reportPath).Root!;
        Assert.Equal("4 1 0", Counters(report));
        var failure = Assert.Single(report.Descendants("failure"));
        Assert.Equal("ASSERTION_ERROR", failure.Attribute("type")?.Value);
        Assert.False(failure.Value.Contains((char)27), "报告不应包含终端颜色代码");
        Assert.Equal("adds #2 (2, 2, 5)", failure.Parent!.Attribute("name")?.Value);
        Assert.Equal("tests/each_test.old8:math", failure.Parent.Attribute("classname")?.Value);

        var passed = RunApp(project, mode, "tests/each_test.old8", "--test-junit", reportPath, "--test-filter", "math/plain");
        Assert.Equal(0, passed.ExitCode);
        Assert.Equal("1 0 0", Counters(XDocument.Load(reportPath).Root!));

        var crashed = RunApp(project, mode, "tests/crash_test.old8", "--test-junit", reportPath);
        Assert.NotEqual(0, crashed.ExitCode);
        report = XDocument.Load(reportPath).Root!;
        Assert.Equal("5 1 1", Counters(report));
        Assert.Contains("after tests", Assert.Single(report.Descendants("error")).Value);

        var noMatch = RunApp(project, mode, "tests/each_test.old8", "--test-junit", reportPath, "--test-filter", "none");
        Assert.NotEqual(0, noMatch.ExitCode);
        Assert.Equal("1 0 1", Counters(XDocument.Load(reportPath).Root!));

        var broken = RunApp(project, mode, "tests/broken_test.old8", "--test-junit", reportPath);
        Assert.NotEqual(0, broken.ExitCode);
        Assert.False(File.Exists(reportPath) && !XDocument.Load(reportPath).Descendants("error").Any(),
            "脚本无法解析时不应留下上次的报告");
    }

    private static string Counters(XElement root) => string.Join(' ',
        counterAttributes.Select(name => root.Attribute(name)?.Value));

    private static List<JsonElement> ReadEvents(string path)
    {
        return [.. File.ReadAllLines(path)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => JsonDocument.Parse(line).RootElement.Clone())];
    }

    private (int ExitCode, string Stdout, string Stderr) RunApp(string workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(BuildArtifactLocator.AppAssemblyPath);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(30_000), "Old8Lang.App 进程执行超时");
        return (process.ExitCode, stdout, stderr);
    }
}
