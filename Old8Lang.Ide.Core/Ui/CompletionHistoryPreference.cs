namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// 会话内、默认关闭的补全接受偏好。仅保留有界的内存计数，不写文件也不上传。
/// 值用于客户端候选 Priority 的时刻，只在匹配质量与其它条件同分时改变顺序。
/// </summary>
public sealed class CompletionHistoryPreference
{
    public const int DefaultCapacity = 100;

    private sealed record Entry(int Count, long LastSequence);

    private readonly int _capacity;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private bool _enabled;
    private long _sequence;
    private string? _scope;

    public CompletionHistoryPreference(int capacity = DefaultCapacity)
    {
        _capacity = Math.Clamp(capacity, 1, 1024);
    }

    public bool Enabled => _enabled;
    public string? Scope => _scope;
    public int Count => _entries.Count;

    public static string BuildKey(string? label, string? detail) =>
        (label ?? "") + "\u001f" + (detail ?? "");

    public void SetEnabled(bool enabled)
    {
        if (_enabled == enabled)
        {
            return;
        }

        _enabled = enabled;
        Reset();
    }

    public void SetScope(string? scope)
    {
        var normalized = string.IsNullOrWhiteSpace(scope) ? null : scope.Trim();
        if (string.Equals(_scope, normalized, StringComparison.OrdinalIgnoreCase))
        {
            _scope = normalized;
            return;
        }

        _scope = normalized;
        Reset();
    }

    public void Clear() => Reset();

    public void Record(string? key)
    {
        if (!_enabled || string.IsNullOrEmpty(key))
        {
            return;
        }

        _sequence++;
        _entries.TryGetValue(key, out var prior);
        _entries[key] = new Entry((prior?.Count ?? 0) + 1, _sequence);
        if (_entries.Count <= _capacity)
        {
            return;
        }

        var oldest = _entries.MinBy(pair => pair.Value.LastSequence);
        if (oldest.Key is not null)
        {
            _entries.Remove(oldest.Key);
        }
    }

    public double PriorityFor(string? key)
    {
        if (!_enabled || string.IsNullOrEmpty(key) ||
            !_entries.TryGetValue(key, out var entry))
        {
            return 0;
        }

        var boundedCount = Math.Min(entry.Count, 100);
        var recency = _sequence > 0 ? (double)entry.LastSequence / _sequence : 0;
        return boundedCount * 0.001 + recency * 0.0001;
    }

    private void Reset()
    {
        _entries.Clear();
        _sequence = 0;
    }
}
