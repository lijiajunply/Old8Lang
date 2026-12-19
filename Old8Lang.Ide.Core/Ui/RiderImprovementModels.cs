using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Ide.Core.Ui;

public sealed record NavigationSelection(
    int StartLine,
    int StartColumn,
    int EndLine,
    int EndColumn);

public sealed record NavigationLocation(
    string FilePath,
    int Line,
    int Column,
    NavigationSelection? Selection = null)
{
    public bool SamePosition(NavigationLocation other) =>
        string.Equals(NormalizePath(FilePath), NormalizePath(other.FilePath), StringComparison.OrdinalIgnoreCase) &&
        Line == other.Line &&
        Column == other.Column;

    private static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path.Trim();
        }
    }

    public bool SameLocation(NavigationLocation other) =>
        SamePosition(other) && Selection == other.Selection;
}

/// <summary>
/// 桌面导航位置栈：前进/后退各自维护独立栈，新访问清空前进分支；
/// 最近编辑仅由真实文本变更写入，最近位置按访问顺序去重保留。
/// </summary>
public sealed class NavigationHistory
{
    public const int DefaultRecentLimit = 30;

    private readonly List<NavigationLocation> _back = [];
    private readonly List<NavigationLocation> _forward = [];
    private readonly List<NavigationLocation> _recent = [];
    private readonly List<NavigationLocation> _edits = [];
    private readonly int _recentLimit;
    private NavigationLocation? _current;

    public NavigationHistory(int recentLimit = DefaultRecentLimit)
    {
        _recentLimit = Math.Max(1, recentLimit);
    }

    public NavigationLocation? Current => _current;
    public IReadOnlyList<NavigationLocation> BackStack => _back;
    public IReadOnlyList<NavigationLocation> ForwardStack => _forward;
    public IReadOnlyList<NavigationLocation> RecentLocations => _recent;
    public NavigationLocation? LastEdit => _edits.Count > 0 ? _edits[0] : null;
    public IReadOnlyList<NavigationLocation> EditHistory => _edits;

    public void RecordVisit(NavigationLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        if (_current is not null && _current.SamePosition(location))
        {
            _current = location;
            AddRecent(location);
            return;
        }

        if (_current is not null)
        {
            _back.Add(_current);
        }

        _forward.Clear();
        _current = location;
        AddRecent(location);
    }

    public void RecordEdit(NavigationLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        _edits.RemoveAll(item => item.SamePosition(location));
        _edits.Insert(0, location);
        if (_edits.Count > _recentLimit)
        {
            _edits.RemoveRange(_recentLimit, _edits.Count - _recentLimit);
        }

        AddRecent(location);
    }

    public bool GoBack(out NavigationLocation? target)
    {
        if (_back.Count == 0)
        {
            target = null;
            return false;
        }

        if (_current is not null)
        {
            _forward.Add(_current);
        }

        target = _back[^1];
        _back.RemoveAt(_back.Count - 1);
        _current = target;
        AddRecent(target);
        return true;
    }

    public bool GoForward(out NavigationLocation? target)
    {
        if (_forward.Count == 0)
        {
            target = null;
            return false;
        }

        if (_current is not null)
        {
            _back.Add(_current);
        }

        target = _forward[^1];
        _forward.RemoveAt(_forward.Count - 1);
        _current = target;
        AddRecent(target);
        return true;
    }

    public void Clear()
    {
        _back.Clear();
        _forward.Clear();
        _recent.Clear();
        _edits.Clear();
        _current = null;
    }

    private void AddRecent(NavigationLocation location)
    {
        _recent.RemoveAll(item => item.SamePosition(location));
        _recent.Insert(0, location);
        if (_recent.Count > _recentLimit)
        {
            _recent.RemoveRange(_recentLimit, _recent.Count - _recentLimit);
        }
    }
}

public sealed record LspRequestTicket(
    string ServiceInstance,
    string DocumentUri,
    int DocumentVersion,
    string Feature,
    long Sequence);

/// <summary>
/// 客户端请求生命周期：同一功能+文档只保留最新请求并取消前一个，旧响应、取消或服务重启后
/// 必须通过票据校验才能提交到界面；各功能之间互不影响。
/// </summary>
public sealed class LspRequestCoordinator
{
    private sealed record ActiveRequest(long Sequence, CancellationTokenSource Cancellation);
    private readonly object _gate = new();
    private readonly Dictionary<(string Feature, string Uri), ActiveRequest> _active = new();
    private string _serviceInstance = Guid.NewGuid().ToString("N");
    private long _sequence;
    private long _serviceGeneration;

    public string ServiceInstance
    {
        get
        {
            lock (_gate)
            {
                return _serviceInstance;
            }
        }
    }

    public long ServiceGeneration
    {
        get
        {
            lock (_gate)
            {
                return _serviceGeneration;
            }
        }
    }

    public (LspRequestTicket Ticket, CancellationToken CancellationToken) Begin(
        string feature,
        string documentUri,
        int documentVersion)
    {
        lock (_gate)
        {
            var key = (feature, documentUri);
            if (_active.Remove(key, out var previous))
            {
                previous.Cancellation.Cancel();
                previous.Cancellation.Dispose();
            }

            var cts = new CancellationTokenSource();
            var sequence = ++_sequence;
            _active[key] = new ActiveRequest(sequence, cts);
            var ticket = new LspRequestTicket(_serviceInstance, documentUri, documentVersion, feature, sequence);
            return (ticket, cts.Token);
        }
    }

    /// <summary>响应提交前校验：服务实例与同一功能+文档的最新序号必须一致。</summary>
    public bool IsCurrent(LspRequestTicket ticket)
    {
        lock (_gate)
        {
            if (!string.Equals(ticket.ServiceInstance, _serviceInstance, StringComparison.Ordinal))
            {
                return false;
            }

            var key = (ticket.Feature, ticket.DocumentUri);
            return _active.TryGetValue(key, out var active) && active.Sequence == ticket.Sequence;
        }
    }

    public bool IsValidForVersion(LspRequestTicket ticket, int currentDocumentVersion) =>
        ticket.DocumentVersion == currentDocumentVersion && IsCurrent(ticket);

    public void Complete(LspRequestTicket ticket)
    {
        lock (_gate)
        {
            var key = (ticket.Feature, ticket.DocumentUri);
            if (_active.TryGetValue(key, out var active) && active.Sequence == ticket.Sequence)
            {
                _active.Remove(key);
                active.Cancellation.Dispose();
            }
        }
    }

    public void Invalidate(string feature, string documentUri)
    {
        lock (_gate)
        {
            var key = (feature, documentUri);
            if (_active.Remove(key, out var active))
            {
                active.Cancellation.Cancel();
                active.Cancellation.Dispose();
            }
        }
    }

    public void InvalidateDocument(string documentUri)
    {
        lock (_gate)
        {
            var keys = _active.Keys.Where(key => string.Equals(key.Uri, documentUri, StringComparison.Ordinal)).ToList();
            foreach (var key in keys)
            {
                if (_active.Remove(key, out var active))
                {
                    active.Cancellation.Cancel();
                    active.Cancellation.Dispose();
                }
            }
        }
    }

    public void InvalidateAll()
    {
        lock (_gate)
        {
            foreach (var active in _active.Values)
            {
                active.Cancellation.Cancel();
                active.Cancellation.Dispose();
            }

            _active.Clear();
        }
    }

    public void OnServiceRestarted()
    {
        lock (_gate)
        {
            _serviceGeneration++;
            _serviceInstance = Guid.NewGuid().ToString("N");
            foreach (var active in _active.Values)
            {
                active.Cancellation.Cancel();
                active.Cancellation.Dispose();
            }

            _active.Clear();
        }
    }
}

public sealed record CompletionLabelDetails(string Detail, string Description)
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(Detail) && string.IsNullOrWhiteSpace(Description);

    public string DisplayText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Description)) return Detail ?? "";
            if (string.IsNullOrWhiteSpace(Detail)) return Description;
            return $"{Detail} · {Description}";
        }
    }
}

/// <summary>桌面补全排序与标签详情解析：读取服务 SortText 与服务来源，保持稳定顺序。</summary>
public static class CompletionItemOrdering
{
    public static IReadOnlyList<LspCompletionItem> Order(IReadOnlyList<LspCompletionItem>? items)
    {
        if (items is null || items.Count == 0)
        {
            return [];
        }

        var ordered = items
            .Select((item, index) => (item, index))
            .OrderBy(pair => string.IsNullOrEmpty(pair.item.SortText) ? pair.item.Label : pair.item.SortText,
                StringComparer.Ordinal)
            .ThenBy(pair => pair.item.Label, StringComparer.Ordinal)
            .ThenBy(pair => pair.index)
            .ToList();
        var result = new List<LspCompletionItem>(ordered.Count);
        var indexByKey = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (item, _) in ordered)
        {
            var key = BuildDedupeKey(item);
            if (indexByKey.TryGetValue(key, out var existingIndex))
            {
                if (CompletionRichness(item) > CompletionRichness(result[existingIndex]))
                {
                    result[existingIndex] = item;
                }

                continue;
            }

            indexByKey[key] = result.Count;
            result.Add(item);
        }

        return result;
    }

    private static string BuildDedupeKey(LspCompletionItem item)
    {
        var builder = new System.Text.StringBuilder();
        void Append(string? value)
        {
            builder.Append(value?.Length ?? -1).Append(':').Append(value).Append('|');
        }

        Append(item.Label);
        Append(item.Kind?.ToString());
        Append(item.Detail);
        Append(item.InsertText);
        Append(item.InsertTextFormat?.ToString());
        Append(item.SortText);
        Append(item.FilterText);
        Append(item.LabelDetails?.GetRawText());
        Append(item.TextEdit?.NewText);
        if (item.TextEdit is { Range: { } range })
        {
            Append(range.Start.Line + ":" + range.Start.Character);
            Append(range.End.Line + ":" + range.End.Character);
        }
        else
        {
            Append(null);
            Append(null);
        }

        Append(item.AdditionalTextEdits?.Count.ToString());
        if (item.AdditionalTextEdits is not null)
        {
            foreach (var edit in item.AdditionalTextEdits)
            {
                Append(edit.Range.Start.Line + ":" + edit.Range.Start.Character);
                Append(edit.Range.End.Line + ":" + edit.Range.End.Character);
                Append(edit.NewText);
            }
        }

        return builder.ToString();
    }

    private static int CompletionRichness(LspCompletionItem item)
    {
        var richness = 0;
        if (item.Documentation is { ValueKind: not System.Text.Json.JsonValueKind.Undefined and not System.Text.Json.JsonValueKind.Null })
        {
            richness += 4;
        }

        if (!string.IsNullOrWhiteSpace(item.Detail)) richness += 2;
        if (!string.IsNullOrWhiteSpace(item.InsertText)) richness += 1;
        return richness;
    }

    public static CompletionLabelDetails ReadLabelDetails(LspCompletionItem item)
    {
        if (item.LabelDetails is not { ValueKind: System.Text.Json.JsonValueKind.Object } details)
        {
            return new CompletionLabelDetails("", "");
        }

        var detail = ReadString(details, "detail");
        var description = ReadString(details, "description");
        return new CompletionLabelDetails(detail, description);
    }

    private static string ReadString(System.Text.Json.JsonElement parent, string property)
    {
        return parent.TryGetProperty(property, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String
            ? value.GetString() ?? ""
            : "";
    }

    /// <summary>读取 LSP Documentation（字符串或 MarkupContent），用于补全详情。</summary>
    public static string ReadDocumentationText(LspCompletionItem item)
    {
        if (item.Documentation is not { } documentation)
        {
            return "";
        }

        if (documentation.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            return documentation.GetString() ?? "";
        }

        if (documentation.ValueKind == System.Text.Json.JsonValueKind.Object &&
            documentation.TryGetProperty("value", out var value) &&
            value.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            return value.GetString() ?? "";
        }

        return "";
    }
}

/// <summary>桌面按项目根下发的配置载荷：不包含环境变量值、工具路径或本机文件路径信息。</summary>
public sealed record ProjectConfigurationItem(
    string RootUri,
    string? Mode,
    bool ParameterHints,
    bool InferredTypes,
    bool CodeLensReferences,
    IReadOnlyDictionary<string, string> Rules,
    string DiagnosticsLevel);

public static class ProjectConfigurationPayloadBuilder
{
    public static object Build(
        string rootDirectory,
        string? mode,
        bool parameterHints,
        bool inferredTypes,
        bool codeLensReferences,
        IReadOnlyDictionary<string, string>? rules = null,
        string diagnosticsLevel = "warning")
    {
        var entry = new ProjectConfigurationItem(
            LspClient.ToDocumentUri(Path.GetFullPath(rootDirectory)),
            NormalizeMode(mode),
            parameterHints,
            inferredTypes,
            codeLensReferences,
            new Dictionary<string, string>(rules ?? new Dictionary<string, string>(), StringComparer.Ordinal),
            string.IsNullOrWhiteSpace(diagnosticsLevel) ? "warning" : diagnosticsLevel.Trim().ToLowerInvariant());
        return new { projects = new[] { entry } };
    }

    public static string? NormalizeMode(string? mode)
    {
        return (mode ?? "").Trim().ToLowerInvariant() switch
        {
            "interpreter" => "interpreter",
            "il" => "il",
            "vm" => "vm",
            _ => null
        };
    }
}

public sealed record InlayLabelEntry(int Offset, string Label, bool IsDebugValue, int Priority);

/// <summary>行内标签合并：同一偏移先保留暂停值，再合并其余标签，避免只显示第一项。</summary>
public static class InlayHintComposer
{
    public static IReadOnlyList<(int Offset, string Label, bool IsDebugValue)> Compose(
        IEnumerable<InlayLabelEntry> entries,
        int documentLength)
    {
        var clamped = entries
            .Where(entry => entry.Offset >= 0 && entry.Offset <= documentLength && !string.IsNullOrWhiteSpace(entry.Label))
            .Select(entry => entry with { Offset = Math.Clamp(entry.Offset, 0, documentLength), Label = entry.Label.Trim() })
            .ToList();

        var result = new List<(int Offset, string Label, bool IsDebugValue)>();
        foreach (var group in clamped.GroupBy(entry => entry.Offset).OrderBy(group => group.Key))
        {
            var ordered = group
                .OrderByDescending(entry => entry.IsDebugValue)
                .ThenByDescending(entry => entry.Priority)
                .ToList();
            var debug = ordered.FirstOrDefault(entry => entry.IsDebugValue);
            if (debug is not null)
            {
                result.Add((group.Key, debug.Label, true));
                continue;
            }

            var labels = ordered
                .Select(entry => entry.Label)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (labels.Count > 0)
            {
                result.Add((group.Key, string.Join(" · ", labels), false));
            }
        }

        return result;
    }
}

public sealed record VisibleRange(int StartLine, int EndLine)
{
    public bool IsValid => EndLine >= StartLine;
}

public static class LspVisibleRange
{
    public static VisibleRange FromViewport(int firstVisibleLine, int lastVisibleLine, int lineCount)
    {
        if (lineCount <= 0)
        {
            return new VisibleRange(0, 0);
        }

        var start = Math.Clamp(firstVisibleLine, 0, lineCount - 1);
        var end = Math.Clamp(lastVisibleLine, start, lineCount - 1);
        return new VisibleRange(start, end);
    }
}
