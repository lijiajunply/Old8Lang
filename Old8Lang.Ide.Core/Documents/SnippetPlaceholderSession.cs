namespace Old8Lang.Ide.Core.Documents;

public sealed record SnippetPlaceholderNavigation(
    bool Handled,
    int SelectionStart,
    int SelectionLength,
    bool Ended);

/// <summary>
/// 一次片段展开后的占位符会话。只保存当前片段展开的内存范围；
/// 文档变化时按偏移调整，无法边界对齐或切换文档即结束。
/// </summary>
public sealed class SnippetPlaceholderSession
{
    private sealed class Segment
    {
        public int Start { get; set; }
        public int End { get; set; }
    }

    private readonly List<Segment> _segments;
    private readonly int _finalOffset;
    private int _currentOrdinal = -1;

    private SnippetPlaceholderSession(List<Segment> segments, int finalOffset, int initialCaretOffset)
    {
        _segments = segments;
        _finalOffset = finalOffset;
        for (var ordinal = 0; ordinal < _segments.Count; ordinal++)
        {
            var segment = _segments[ordinal];
            if (initialCaretOffset >= segment.Start && initialCaretOffset <= segment.End)
            {
                _currentOrdinal = ordinal;
                break;
            }
        }
    }

    public int Count => _segments.Count;
    public bool IsActive => _segments.Count > 0;

    public IReadOnlyList<SnippetExpander.Placeholder> Snapshot() =>
        _segments.Select((segment, ordinal) =>
            new SnippetExpander.Placeholder(ordinal + 1, segment.Start, segment.End)).ToList();

    public bool TryGetCurrentRange(out int start, out int length)
    {
        if (_currentOrdinal < 0 || _currentOrdinal >= _segments.Count)
        {
            start = 0;
            length = 0;
            return false;
        }

        var segment = _segments[_currentOrdinal];
        start = segment.Start;
        length = Math.Max(0, segment.End - segment.Start);
        return length > 0;
    }

    public bool ContainsCaret(int caretOffset)
    {
        if (caretOffset == _finalOffset)
        {
            return true;
        }

        return _segments.Any(segment =>
            caretOffset >= segment.Start && caretOffset <= segment.End);
    }

    public static SnippetPlaceholderSession? FromExpansion(
        SnippetExpander.Result expansion,
        int baseOffset,
        int initialCaretOffset)
    {
        var segments = expansion.Placeholders
            .Where(placeholder => placeholder.Index > 0 && placeholder.End >= placeholder.Start)
            .OrderBy(placeholder => placeholder.Index)
            .ThenBy(placeholder => placeholder.Start)
            .Select(placeholder => new Segment
            {
                Start = baseOffset + placeholder.Start,
                End = baseOffset + placeholder.End
            })
            .ToList();
        if (segments.Count == 0)
        {
            return null;
        }

        var finalPlaceholder = expansion.Placeholders.FirstOrDefault(placeholder => placeholder.Index == 0);
        var finalOffset = finalPlaceholder is not null
            ? baseOffset + finalPlaceholder.Start
            : baseOffset + expansion.Text.Length;
        return new SnippetPlaceholderSession(segments, finalOffset, initialCaretOffset);
    }

    public SnippetPlaceholderNavigation Move(int caretOffset, bool backward)
    {
        if (_segments.Count == 0)
        {
            return new SnippetPlaceholderNavigation(false, caretOffset, 0, true);
        }

        if (_currentOrdinal < 0)
        {
            _currentOrdinal = backward ? _segments.Count - 1 : 0;
        }
        else
        {
            var next = backward ? _currentOrdinal - 1 : _currentOrdinal + 1;
            if (next < 0)
            {
                return new SnippetPlaceholderNavigation(true, caretOffset, 0, false);
            }

            if (next >= _segments.Count)
            {
                _currentOrdinal = _segments.Count;
                return new SnippetPlaceholderNavigation(true, _finalOffset, 0, true);
            }

            _currentOrdinal = next;
        }

        var target = _segments[_currentOrdinal];
        return new SnippetPlaceholderNavigation(
            true,
            target.Start,
            Math.Max(0, target.End - target.Start),
            false);
    }

    public bool OnDocumentChanged(int offset, int removalLength, int insertionLength)
    {
        var delta = insertionLength - removalLength;
        var changedEnd = offset + removalLength;
        if (removalLength > 0)
        {
            var touchedCount = 0;
            foreach (var segment in _segments)
            {
                if (offset >= segment.End || changedEnd <= segment.Start)
                {
                    continue;
                }

                touchedCount++;
                if (offset < segment.Start || changedEnd > segment.End)
                {
                    _segments.Clear();
                    return false;
                }
            }

            if (touchedCount > 1)
            {
                _segments.Clear();
                return false;
            }
        }

        foreach (var segment in _segments)
        {
            var start = MapOffset(segment.Start, offset, changedEnd, delta);
            var end = MapOffset(segment.End, offset, changedEnd, delta);
            if (end < start)
            {
                _segments.Clear();
                return false;
            }

            segment.Start = start;
            segment.End = end;
        }

        return _segments.Count > 0;
    }

    private static int MapOffset(int value, int changeStart, int changeEnd, int delta)
    {
        if (value < changeStart)
        {
            return value;
        }

        if (value >= changeEnd)
        {
            return value + delta;
        }

        return changeStart;
    }
}
