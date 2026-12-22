using System.Text.RegularExpressions;

namespace Old8Lang.Ide.Core.Dap;

/// <summary>
/// 单步调试变量值变更追踪器：记录同一函数帧在上一次暂停时的变量快照，
/// 单步推进后自动识别值发生变化的变量并标亮。
/// </summary>
public sealed class DebugValueDiffTracker
{
    private string? _lastFrameKey;
    private Dictionary<string, string> _previousValues = new(StringComparer.Ordinal);
    private Dictionary<string, string> _currentValues = new(StringComparer.Ordinal);

    /// <summary>开始新一轮暂停快照采集。</summary>
    public void BeginPauseSnapshot(string frameKey)
    {
        if (string.Equals(_lastFrameKey, frameKey, StringComparison.Ordinal))
        {
            _previousValues = _currentValues;
        }
        else
        {
            _previousValues = new Dictionary<string, string>(StringComparer.Ordinal);
            _lastFrameKey = frameKey;
        }

        _currentValues = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>记录当前暂停下的变量值，并返回与同帧上一步相比是否发生变化。</summary>
    public bool RecordAndCheckChanged(string variablePath, string value)
    {
        _currentValues[variablePath] = value;
        return _previousValues.TryGetValue(variablePath, out var prev)
            && !string.Equals(prev, value, StringComparison.Ordinal);
    }

    /// <summary>会话结束或重启时清空历史快照。</summary>
    public void Reset()
    {
        _lastFrameKey = null;
        _previousValues.Clear();
        _currentValues.Clear();
    }
}

/// <summary>
/// 「运行到光标」一次性临时断点协调器：记录临时断点位置以及该行原本是否存在用户断点，
/// 确保命中或终止后只清理临时断点，绝不误删用户真实断点。
/// </summary>
public sealed class RunToCursorTracker
{
    public sealed record TemporaryBreakpoint(string FilePath, int Line, bool HadExistingUserBreakpoint);

    public TemporaryBreakpoint? Active { get; private set; }

    public TemporaryBreakpoint Arm(string filePath, int line, bool alreadyHasUserBreakpoint)
    {
        var bp = new TemporaryBreakpoint(filePath, line, alreadyHasUserBreakpoint);
        Active = bp;
        return bp;
    }

    /// <summary>消费并清除当前临时断点；返回是否需要从断点列表移除该行。</summary>
    public TemporaryBreakpoint? Consume()
    {
        var current = Active;
        Active = null;
        return current;
    }

    public bool ShouldRemoveOnConsume(TemporaryBreakpoint bp) => !bp.HadExistingUserBreakpoint;
}

/// <summary>调试控制台 REPL 历史记录导航器（支持 ↑/↓ 回溯）。</summary>
public sealed class DebugReplHistory(int maxEntries = 100)
{
    private readonly List<string> _entries = [];
    private int _cursor = -1;

    public IReadOnlyList<string> Entries => _entries;

    public void Record(string expression)
    {
        var trimmed = expression.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return;
        if (_entries.Count == 0 || !string.Equals(_entries[^1], trimmed, StringComparison.Ordinal))
        {
            _entries.Add(trimmed);
            if (_entries.Count > maxEntries)
            {
                _entries.RemoveAt(0);
            }
        }

        _cursor = _entries.Count;
    }

    public string? NavigateUp()
    {
        if (_entries.Count == 0) return null;
        _cursor = _cursor <= 0 ? 0 : _cursor - 1;
        return _entries[_cursor];
    }

    public string? NavigateDown()
    {
        if (_entries.Count == 0) return null;
        if (_cursor >= _entries.Count - 1)
        {
            _cursor = _entries.Count;
            return string.Empty;
        }

        _cursor++;
        return _entries[_cursor];
    }
}

/// <summary>从 IL 模式运行输出中解析出的源码异常栈帧。</summary>
public sealed record IlExceptionFrame(
    string DisplayText,
    string FilePath,
    int Line,
    int Column);

/// <summary>解析 Old8Lang IL 模式 Portable PDB / 执行位置跟踪输出的源码栈帧。</summary>
public static partial class IlExceptionStackParser
{
    [GeneratedRegex(@"\[Old8Lang\]\s+(?<path>.+?)\((?<line>\d+):(?<col>\d+)\)", RegexOptions.Compiled)]
    private static partial Regex Old8LocationRegex();

    [GeneratedRegex(@"\bin\s+(?<path>.+?\.old8):line\s+(?<line>\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex ClrPdbLocationRegex();

    public static IReadOnlyList<IlExceptionFrame> Parse(string output)
    {
        if (string.IsNullOrWhiteSpace(output)) return [];

        List<IlExceptionFrame> frames = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) continue;

            var m1 = Old8LocationRegex().Match(line);
            if (m1.Success
                && int.TryParse(m1.Groups["line"].Value, out var l1)
                && int.TryParse(m1.Groups["col"].Value, out var c1))
            {
                var path = m1.Groups["path"].Value.Trim();
                var key = $"{path}:{l1}:{c1}";
                if (seen.Add(key))
                {
                    frames.Add(new IlExceptionFrame($"{Path.GetFileName(path)}:{l1}:{c1} — {line}", path, l1, c1));
                }

                continue;
            }

            var m2 = ClrPdbLocationRegex().Match(line);
            if (m2.Success && int.TryParse(m2.Groups["line"].Value, out var l2))
            {
                var path = m2.Groups["path"].Value.Trim();
                var key = $"{path}:{l2}:1";
                if (seen.Add(key))
                {
                    frames.Add(new IlExceptionFrame($"{Path.GetFileName(path)}:{l2} — {line}", path, l2, 1));
                }
            }
        }

        return frames;
    }
}
