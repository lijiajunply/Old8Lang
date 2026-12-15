using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.ProjectManagement;
using Old8Lang.Testing;

namespace Old8Lang.App.Testing;

/// <summary>显式测试运行选项（由 CLI 全局选项解析）。</summary>
public sealed record TestRunOptions(
    bool Enabled,
    string? RunId,
    IReadOnlyList<string> Filters,
    string? EventsPath);

/// <summary>测试协议事件（JSONL，每行一个对象）。</summary>
public sealed class TestRunEvent
{
    [JsonPropertyName("protocolVersion")] public int ProtocolVersion { get; set; } = 1;
    [JsonPropertyName("runId")] public string RunId { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("file")] public string? File { get; set; }
    [JsonPropertyName("suite")] public string? Suite { get; set; }
    [JsonPropertyName("case")] public string? Case { get; set; }
    [JsonPropertyName("caseId")] public string? CaseId { get; set; }
    [JsonPropertyName("line")] public int? Line { get; set; }
    [JsonPropertyName("column")] public int? Column { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("durationMs")] public long? DurationMs { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("runtimeDiscovered")] public bool? RuntimeDiscovered { get; set; }
    [JsonPropertyName("total")] public int? Total { get; set; }
    [JsonPropertyName("passed")] public int? Passed { get; set; }
    [JsonPropertyName("failed")] public int? Failed { get; set; }
}

/// <summary>显式测试运行入口：把 CLI 选项接入 Runtime TestRunner 的事件与筛选。</summary>
public static class TestModeSession
{
    private static TestRunOptions? _options;

    public static void Configure(TestRunOptions options)
    {
        _options = options;
    }

    public static TestRunSession? BeginForFile(string filePath, string code)
    {
        var options = _options;
        if (options is null || !options.Enabled)
        {
            return null;
        }

        return new TestRunSession(options, filePath, code);
    }
}

/// <summary>单次测试文件执行会话；结束时触发完成事件并清理 Runtime 回调。</summary>
public sealed class TestRunSession : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly TestRunOptions _options;
    private readonly string _runId;
    private readonly string _relativePath;
    private readonly List<TestCaseCandidate> _discovered;
    private readonly HashSet<int> _usedCandidates = [];
    private readonly Dictionary<TestRunner.TestCase, TestCaseCandidate> _mapping = new();
    private readonly StreamWriter? _writer;
    private int _completed;
    private int _passed;
    private int _failed;
    private int _filterEvaluations;
    private int _filterMatched;
    private string? _error;
    private bool _disposed;

    internal TestRunSession(TestRunOptions options, string filePath, string code)
    {
        _options = options;
        _runId = string.IsNullOrWhiteSpace(options.RunId) ? Guid.NewGuid().ToString("N") : options.RunId!;

        var fullPath = Path.GetFullPath(filePath);
        var directory = Path.GetDirectoryName(fullPath) ?? Directory.GetCurrentDirectory();
        var projectRoot = ProjectConfig.FindProjectRoot(directory);
        _relativePath = (projectRoot != null
                ? Path.GetRelativePath(projectRoot, fullPath)
                : Path.GetFileName(fullPath))
            .Replace('\\', '/');

        _discovered = TestDiscovery.Discover(code, fullPath).ToList();

        if (!string.IsNullOrWhiteSpace(options.EventsPath))
        {
            var eventsPath = Path.GetFullPath(options.EventsPath!);
            var eventsDirectory = Path.GetDirectoryName(eventsPath);
            if (!string.IsNullOrEmpty(eventsDirectory))
            {
                Directory.CreateDirectory(eventsDirectory);
            }

            _writer = new StreamWriter(
                new FileStream(eventsPath, FileMode.Create, FileAccess.Write, FileShare.Read),
                new UTF8Encoding(false))
            {
                AutoFlush = true
            };
        }

        // 显式测试运行从空注册表开始，避免同进程残留；脚本自身的 TestRunner.Clear 仍照常工作
        TestRunner.Clear();
        TestRunner.Filter = OnFilter;
        TestRunner.TestRegistered = OnTestRegistered;
        TestRunner.TestCompleted = OnTestCompleted;

        WriteEvent(new TestRunEvent
        {
            RunId = _runId,
            Kind = "start",
            File = _relativePath
        });
    }

    /// <summary>显式测试运行是否应以非零退出码结束</summary>
    public bool ShouldExitNonZero
    {
        get
        {
            var status = ComputeStatus();
            return _failed > 0 || _error is not null || status == "no-match";
        }
    }

    public void MarkFailure(string message)
    {
        _error ??= message;
    }

    private void OnTestRegistered(TestRunner.TestSuite suite, TestRunner.TestCase test)
    {
        for (var i = 0; i < _discovered.Count; i++)
        {
            if (_usedCandidates.Contains(i))
            {
                continue;
            }

            var candidate = _discovered[i];
            if (!string.Equals(candidate.SuiteName, suite.Name, StringComparison.Ordinal) ||
                !string.Equals(candidate.CaseName, test.Name, StringComparison.Ordinal))
            {
                continue;
            }

            _usedCandidates.Add(i);
            _mapping[test] = candidate;
            return;
        }
    }

    private bool OnFilter(TestRunner.TestSuite suite, TestRunner.TestCase test)
    {
        _filterEvaluations++;
        if (_options.Filters.Count == 0)
        {
            _filterMatched++;
            return true;
        }

        if (!_mapping.TryGetValue(test, out var candidate))
        {
            // 动态注册无法静态精确定位，只在未要求筛选时运行（筛选时由客户端明确选择整组运行）
            return false;
        }

        var id = TestDiscovery.BuildCaseId(_relativePath, candidate);
        var qualified = $"{candidate.SuiteName}/{candidate.CaseName}";
        if (_options.Filters.Any(filter =>
                string.Equals(filter, id, StringComparison.Ordinal) ||
                string.Equals(filter, qualified, StringComparison.Ordinal)))
        {
            _filterMatched++;
            return true;
        }

        return false;
    }

    private void OnTestCompleted(TestRunner.TestSuite suite, TestRunner.TestCase test, TestRunner.TestResult result)
    {
        _completed++;
        if (result.Passed)
        {
            _passed++;
        }
        else
        {
            _failed++;
        }

        if (_mapping.TryGetValue(test, out var candidate))
        {
            var id = TestDiscovery.BuildCaseId(_relativePath, candidate);
            WriteEvent(new TestRunEvent
            {
                RunId = _runId,
                Kind = "case",
                File = _relativePath,
                Suite = suite.Name,
                Case = test.Name,
                CaseId = id,
                Line = candidate.CasePosition.Line,
                Column = candidate.CasePosition.Column,
                Status = result.Passed ? "passed" : "failed",
                DurationMs = result.ElapsedMilliseconds,
                Error = result.ErrorMessage,
                RuntimeDiscovered = false
            });
            return;
        }

        WriteEvent(new TestRunEvent
        {
            RunId = _runId,
            Kind = "case",
            File = _relativePath,
            Suite = suite.Name,
            Case = test.Name,
            CaseId = $"runtime:{suite.Order}/{test.Order}:{suite.Name}/{test.Name}",
            Status = result.Passed ? "passed" : "failed",
            DurationMs = result.ElapsedMilliseconds,
            Error = result.ErrorMessage,
            RuntimeDiscovered = true
        });
    }

    private string ComputeStatus()
    {
        if (_options.Filters.Count > 0 && _filterEvaluations > 0 && _filterMatched == 0)
        {
            return "no-match";
        }

        if (_failed > 0 || _error is not null)
        {
            return "failed";
        }

        if (_completed == 0)
        {
            return "no-tests";
        }

        return "passed";
    }

    private void WriteEvent(TestRunEvent @event)
    {
        if (_writer is null)
        {
            return;
        }

        _writer.WriteLine(JsonSerializer.Serialize(@event, JsonOptions));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var status = _error is null
            ? ComputeStatus()
            : (_options.Filters.Count > 0 && _filterEvaluations > 0 && _filterMatched == 0 ? "no-match" : "failed");

        WriteEvent(new TestRunEvent
        {
            RunId = _runId,
            Kind = "finish",
            File = _relativePath,
            Status = status,
            Error = _error,
            Total = _completed,
            Passed = _passed,
            Failed = _failed
        });

        TestRunner.Filter = null;
        TestRunner.TestRegistered = null;
        TestRunner.TestCompleted = null;
        _writer?.Dispose();
    }
}
