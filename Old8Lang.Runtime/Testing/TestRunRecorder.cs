using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Old8Lang.AST.Expression.StaticValues;

namespace Old8Lang.Testing;

/// <summary>测试运行事件（JSONL 一行）。</summary>
public sealed class TestRunEventRecord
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

/// <summary>
/// 把 Runtime TestRunner 的注册/筛选/结果映射为版本化测试事件，可写入独立 JSONL 文件。
/// 供 CLI 测试模式与 DAP 测试调试共用；不依赖 ProjectSystem。
/// </summary>
public sealed class TestRunRecorder : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _runId;
    private readonly string _relativePath;
    private readonly IReadOnlyList<string> _filters;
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

    public TestRunRecorder(
        string relativePath,
        string code,
        string runId,
        IReadOnlyList<string> filters,
        string? eventsPath)
    {
        _runId = string.IsNullOrWhiteSpace(runId) ? Guid.NewGuid().ToString("N") : runId;
        _relativePath = relativePath.Replace('\\', '/');
        _filters = filters;
        _discovered = TestDiscovery.Discover(code).ToList();

        if (!string.IsNullOrWhiteSpace(eventsPath))
        {
            var fullPath = Path.GetFullPath(eventsPath);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            _writer = new StreamWriter(
                new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.Read),
                new UTF8Encoding(false))
            {
                AutoFlush = true
            };
        }

        TestRunner.Clear();
        TestRunner.Filter = OnFilter;
        TestRunner.TestRegistered = OnTestRegistered;
        TestRunner.TestCompleted = OnTestCompleted;

        WriteEvent(new TestRunEventRecord
        {
            RunId = _runId,
            Kind = "start",
            File = _relativePath
        });
    }

    public int Completed => _completed;
    public int Passed => _passed;
    public int Failed => _failed;
    public string? Error => _error;

    public string Status
    {
        get
        {
            if (_filters.Count > 0 && _filterEvaluations > 0 && _filterMatched == 0)
            {
                return "no-match";
            }

            if (_failed > 0 || _error is not null)
            {
                return "failed";
            }

            return _completed == 0 ? "no-tests" : "passed";
        }
    }

    public bool ShouldExitNonZero => _failed > 0 || _error is not null || Status == "no-match";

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
        if (_filters.Count == 0)
        {
            _filterMatched++;
            return true;
        }

        if (!_mapping.TryGetValue(test, out var candidate))
        {
            return false;
        }

        var id = TestDiscovery.BuildCaseId(_relativePath, candidate);
        var qualified = $"{candidate.SuiteName}/{candidate.CaseName}";
        if (_filters.Any(filter =>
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
            WriteEvent(new TestRunEventRecord
            {
                RunId = _runId,
                Kind = "case",
                File = _relativePath,
                Suite = suite.Name,
                Case = test.Name,
                CaseId = TestDiscovery.BuildCaseId(_relativePath, candidate),
                Line = candidate.CasePosition.Line,
                Column = candidate.CasePosition.Column,
                Status = result.Passed ? "passed" : "failed",
                DurationMs = result.ElapsedMilliseconds,
                Error = result.ErrorMessage,
                RuntimeDiscovered = false
            });
            return;
        }

        WriteEvent(new TestRunEventRecord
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

    private void WriteEvent(TestRunEventRecord record)
    {
        _writer?.WriteLine(JsonSerializer.Serialize(record, JsonOptions));
    }

    /// <summary>取消/中断时调用：不写出 finish 事件，让客户端按未完成处理。</summary>
    public void Abort()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        TestRunner.Filter = null;
        TestRunner.TestRegistered = null;
        TestRunner.TestCompleted = null;
        _writer?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        WriteEvent(new TestRunEventRecord
        {
            RunId = _runId,
            Kind = "finish",
            File = _relativePath,
            Status = Status,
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
