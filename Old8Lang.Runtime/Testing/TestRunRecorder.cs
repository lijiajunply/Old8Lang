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

    /// <summary>参数化声明的用例 ID；只在单组数据的事件中出现，其他事件的字段与之前完全相同。</summary>
    [JsonPropertyName("parentCaseId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ParentCaseId { get; set; }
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
    private readonly Dictionary<TestRunner.ParameterizedTest, TestCaseCandidate?> _parameterizedMapping =
        new(ReferenceEqualityComparer.Instance);
    private readonly string? _junitPath;
    private readonly List<JUnitCase> _junitCases = [];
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
        string? eventsPath,
        string? junitPath = null)
    {
        _runId = string.IsNullOrWhiteSpace(runId) ? Guid.NewGuid().ToString("N") : runId;
        _relativePath = relativePath.Replace('\\', '/');
        _filters = filters;
        _discovered = [.. TestDiscovery.Discover(code)];
        _junitPath = junitPath;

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
        // 同一次 Each 的各组数据共用一个静态声明，只在首组时认领。
        if (test.Parameterized is { } declaration)
        {
            if (!_parameterizedMapping.TryGetValue(declaration, out var shared))
            {
                shared = ClaimCandidate(suite.Name, declaration.Name, isParameterized: true);
                _parameterizedMapping[declaration] = shared;
            }

            if (shared is not null)
            {
                _mapping[test] = shared;
            }

            return;
        }

        if (ClaimCandidate(suite.Name, test.Name, isParameterized: false) is { } candidate)
        {
            _mapping[test] = candidate;
        }
    }

    private TestCaseCandidate? ClaimCandidate(string suiteName, string caseName, bool isParameterized)
    {
        for (var i = 0; i < _discovered.Count; i++)
        {
            var candidate = _discovered[i];
            if (candidate.IsParameterized == isParameterized &&
                string.Equals(candidate.SuiteName, suiteName, StringComparison.Ordinal) &&
                string.Equals(candidate.CaseName, caseName, StringComparison.Ordinal) &&
                _usedCandidates.Add(i))
            {
                return candidate;
            }
        }

        return null;
    }

    private bool OnFilter(TestRunner.TestSuite suite, TestRunner.TestCase test)
    {
        _filterEvaluations++;
        if (_filters.Count > 0 && !MatchesFilter(test))
        {
            return false;
        }

        _filterMatched++;
        return true;
    }

    private bool MatchesFilter(TestRunner.TestCase test)
    {
        // 动态注册无法静态精确定位，筛选时不运行
        if (!_mapping.TryGetValue(test, out var candidate))
        {
            return false;
        }

        string[] accepted =
        [
            TestDiscovery.BuildCaseId(_relativePath, candidate),
            $"{candidate.SuiteName}/{candidate.CaseName}"
        ];
        return _filters.Any(filter => accepted.Any(id =>
            string.Equals(filter, id, StringComparison.Ordinal) ||
            (test.DataIndex > 0 &&
             string.Equals(filter, TestDiscovery.BuildDataCaseId(id, test.DataIndex), StringComparison.Ordinal))));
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

        var candidate = _mapping.GetValueOrDefault(test);
        var declarationId = candidate is not null
            ? TestDiscovery.BuildCaseId(_relativePath, candidate)
            : $"runtime:{suite.Order}/{test.Parameterized?.Order ?? test.Order}:{suite.Name}/{test.Parameterized?.Name ?? test.Name}";
        WriteEvent(new TestRunEventRecord
        {
            RunId = _runId,
            Kind = "case",
            File = _relativePath,
            Suite = suite.Name,
            Case = test.Name,
            CaseId = test.DataIndex > 0 ? TestDiscovery.BuildDataCaseId(declarationId, test.DataIndex) : declarationId,
            ParentCaseId = test.DataIndex > 0 ? declarationId : null,
            Line = candidate?.CasePosition.Line,
            Column = candidate?.CasePosition.Column,
            Status = result.Passed ? "passed" : "failed",
            DurationMs = result.ElapsedMilliseconds,
            Error = result.ErrorMessage,
            RuntimeDiscovered = candidate is null || test.DataIndex > 0
        });

        if (_junitPath is not null)
        {
            _junitCases.Add(new JUnitCase(
                suite.Order, suite.Name, test.Name, result.ElapsedMilliseconds, candidate?.CasePosition.Line,
                result.Passed ? null : result.ErrorMessage ?? "测试失败"));
        }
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

        if (_junitPath is not null)
        {
            var error = _error ?? (Status == "no-match" ? "筛选没有匹配到任何用例，未执行测试" : null);
            JUnitReportWriter.Write(_junitPath, _relativePath, _junitCases, error);
        }
    }
}
