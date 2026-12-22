namespace Old8Lang.Ide.Core.Ui;

public enum UnifiedSearchScope
{
    All,
    Recent,
    Files,
    Symbols,
    Commands
}

public enum UnifiedSearchItemKind
{
    RecentFile,
    RecentCommand,
    File,
    Symbol,
    Command
}

/// <summary>
/// 统一搜索单条结果。纯数据，供 UI 列表渲染与执行路由使用。
/// </summary>
public sealed record UnifiedSearchItem(
    UnifiedSearchItemKind Kind,
    string Title,
    string Subtitle,
    string? ShortcutHint = null,
    string? FilePath = null,
    int Line = 0,
    int Column = 0,
    string? CommandId = null,
    bool IsEnabled = true,
    string? DisabledReason = null,
    int Score = 0)
{
    public string KindBadge => Kind switch
    {
        UnifiedSearchItemKind.RecentFile => "最近文件",
        UnifiedSearchItemKind.RecentCommand => "最近命令",
        UnifiedSearchItemKind.File => "文件",
        UnifiedSearchItemKind.Symbol => "符号",
        UnifiedSearchItemKind.Command => "命令",
        _ => ""
    };

    public string DisplaySubtitle => IsEnabled || string.IsNullOrWhiteSpace(DisabledReason)
        ? Subtitle
        : $"{Subtitle} · 不可用：{DisabledReason}";
}

public sealed record UnifiedSearchResult(
    long SequenceId,
    string Query,
    UnifiedSearchScope Scope,
    IReadOnlyList<UnifiedSearchItem> Items,
    bool IsStale = false,
    string? WarningMessage = null);

public sealed record SearchFileCandidate(string FullPath, string RelativePath, string FileName);

public sealed record SearchSymbolCandidate(
    string Name,
    string? ContainerName,
    string FilePath,
    string RelativePath,
    int Line,
    int Column,
    int Kind);

/// <summary>
/// 统一搜索核心引擎：合并最近项、文件、符号与命令；
/// 支持输入防抖（默认 100ms）、取消前序请求、查询序号丢弃过期结果以及单源异常容错。
/// </summary>
public sealed class UnifiedSearchEngine : IDisposable
{
    private readonly IdeCommandRegistry _commandRegistry;
    private readonly TimeSpan _debounceDelay;
    private readonly Lock _ctsGate = new();
    private CancellationTokenSource? _activeCts;
    private long _latestSequence;

    public UnifiedSearchEngine(IdeCommandRegistry commandRegistry, TimeSpan? debounceDelay = null)
    {
        _commandRegistry = commandRegistry;
        _debounceDelay = debounceDelay ?? TimeSpan.FromMilliseconds(100);
    }

    public long LatestSequence => Volatile.Read(ref _latestSequence);

    public void CancelPending()
    {
        Interlocked.Increment(ref _latestSequence);
        lock (_ctsGate)
        {
            _activeCts?.Cancel();
            _activeCts?.Dispose();
            _activeCts = null;
        }
    }

    public async Task<UnifiedSearchResult?> SearchAsync(
        string? rawQuery,
        UnifiedSearchScope scope,
        IdeCommandContext commandContext,
        Func<IReadOnlyList<string>> recentFilesProvider,
        Func<IReadOnlyList<string>> recentCommandIdsProvider,
        Func<CancellationToken, Task<IReadOnlyList<SearchFileCandidate>>> filesProvider,
        Func<string, CancellationToken, Task<IReadOnlyList<SearchSymbolCandidate>>> symbolsProvider,
        bool skipDebounce = false,
        CancellationToken externalCancellation = default)
    {
        var query = (rawQuery ?? "").Trim();
        var seq = Interlocked.Increment(ref _latestSequence);

        CancellationTokenSource linkedCts;
        lock (_ctsGate)
        {
            _activeCts?.Cancel();
            _activeCts?.Dispose();
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalCancellation);
            _activeCts = linkedCts;
        }

        var ct = linkedCts.Token;

        try
        {
            if (!skipDebounce && _debounceDelay > TimeSpan.Zero && query.Length > 0)
            {
                await Task.Delay(_debounceDelay, ct);
            }

            if (ct.IsCancellationRequested || seq != Volatile.Read(ref _latestSequence))
            {
                return null;
            }

            var items = new List<UnifiedSearchItem>();
            var warnings = new List<string>();

            if (query.Length == 0)
            {
                CollectEmptyQueryItems(
                    scope,
                    commandContext,
                    recentFilesProvider,
                    recentCommandIdsProvider,
                    filesProvider,
                    items,
                    warnings,
                    ct);
            }
            else
            {
                await CollectQueryItemsAsync(
                    query,
                    scope,
                    commandContext,
                    recentFilesProvider,
                    recentCommandIdsProvider,
                    filesProvider,
                    symbolsProvider,
                    items,
                    warnings,
                    ct);
            }

            if (ct.IsCancellationRequested || seq != Volatile.Read(ref _latestSequence))
            {
                return null;
            }

            var ordered = items
                .OrderByDescending(i => i.Score)
                .ThenBy(i => i.Kind)
                .ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase)
                .Take(80)
                .ToArray();

            return new UnifiedSearchResult(
                SequenceId: seq,
                Query: query,
                Scope: scope,
                Items: ordered,
                IsStale: false,
                WarningMessage: warnings.Count > 0 ? string.Join("；", warnings) : null);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private void CollectEmptyQueryItems(
        UnifiedSearchScope scope,
        IdeCommandContext commandContext,
        Func<IReadOnlyList<string>> recentFilesProvider,
        Func<IReadOnlyList<string>> recentCommandIdsProvider,
        Func<CancellationToken, Task<IReadOnlyList<SearchFileCandidate>>> filesProvider,
        List<UnifiedSearchItem> items,
        List<string> warnings,
        CancellationToken ct)
    {
        if (scope is UnifiedSearchScope.All or UnifiedSearchScope.Recent)
        {
            var rank = 1000;
            foreach (var path in recentFilesProvider().Take(10))
            {
                items.Add(new UnifiedSearchItem(
                    UnifiedSearchItemKind.RecentFile,
                    Path.GetFileName(path),
                    path,
                    FilePath: path,
                    Score: rank--));
            }

            foreach (var cmdId in recentCommandIdsProvider().Take(8))
            {
                var desc = _commandRegistry.Find(cmdId);
                if (desc is null) continue;
                var avail = desc.EvaluateAvailability(commandContext);
                items.Add(new UnifiedSearchItem(
                    UnifiedSearchItemKind.RecentCommand,
                    desc.Title,
                    desc.Category,
                    ShortcutHint: _commandRegistry.GetShortcutHint(desc.Id, commandContext),
                    CommandId: desc.Id,
                    IsEnabled: avail.CanExecute,
                    DisabledReason: avail.DisabledReason,
                    Score: rank--));
            }
        }

        if (scope == UnifiedSearchScope.Commands || (scope == UnifiedSearchScope.All && items.Count == 0))
        {
            var rank = 500;
            foreach (var eval in _commandRegistry.EvaluateAll(commandContext))
            {
                items.Add(new UnifiedSearchItem(
                    UnifiedSearchItemKind.Command,
                    eval.Descriptor.Title,
                    eval.Descriptor.Category,
                    ShortcutHint: eval.ShortcutHint,
                    CommandId: eval.Descriptor.Id,
                    IsEnabled: eval.Availability.CanExecute,
                    DisabledReason: eval.Availability.DisabledReason,
                    Score: eval.Availability.CanExecute ? rank-- : rank-- - 200));
            }
        }
        else if (scope == UnifiedSearchScope.Files)
        {
            try
            {
                var files = filesProvider(ct).GetAwaiter().GetResult();
                var rank = 500;
                foreach (var file in files.Take(30))
                {
                    items.Add(new UnifiedSearchItem(
                        UnifiedSearchItemKind.File,
                        file.FileName,
                        file.RelativePath,
                        FilePath: file.FullPath,
                        Score: rank--));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                warnings.Add($"文件索引读取失败：{ex.Message}");
            }
        }
    }

    private async Task CollectQueryItemsAsync(
        string query,
        UnifiedSearchScope scope,
        IdeCommandContext commandContext,
        Func<IReadOnlyList<string>> recentFilesProvider,
        Func<IReadOnlyList<string>> recentCommandIdsProvider,
        Func<CancellationToken, Task<IReadOnlyList<SearchFileCandidate>>> filesProvider,
        Func<string, CancellationToken, Task<IReadOnlyList<SearchSymbolCandidate>>> symbolsProvider,
        List<UnifiedSearchItem> items,
        List<string> warnings,
        CancellationToken ct)
    {
        if (scope is UnifiedSearchScope.All or UnifiedSearchScope.Recent)
        {
            foreach (var path in recentFilesProvider())
            {
                var fileName = Path.GetFileName(path);
                var score = ScoreMatch(query, fileName, path);
                if (score > 0)
                {
                    items.Add(new UnifiedSearchItem(
                        UnifiedSearchItemKind.RecentFile,
                        fileName,
                        path,
                        FilePath: path,
                        Score: score + 60));
                }
            }

            foreach (var cmdId in recentCommandIdsProvider())
            {
                var desc = _commandRegistry.Find(cmdId);
                if (desc is null) continue;
                var hint = _commandRegistry.GetShortcutHint(desc.Id, commandContext);
                var score = ScoreCommand(query, desc, hint);
                if (score > 0)
                {
                    var avail = desc.EvaluateAvailability(commandContext);
                    items.Add(new UnifiedSearchItem(
                        UnifiedSearchItemKind.RecentCommand,
                        desc.Title,
                        desc.Category,
                        ShortcutHint: hint,
                        CommandId: desc.Id,
                        IsEnabled: avail.CanExecute,
                        DisabledReason: avail.DisabledReason,
                        Score: score + 40));
                }
            }
        }

        if (scope is UnifiedSearchScope.All or UnifiedSearchScope.Commands)
        {
            var seenRecentCommands = items
                .Where(i => i.Kind == UnifiedSearchItemKind.RecentCommand && i.CommandId is not null)
                .Select(i => i.CommandId!)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var eval in _commandRegistry.EvaluateAll(commandContext))
            {
                if (seenRecentCommands.Contains(eval.Descriptor.Id)) continue;
                var score = ScoreCommand(query, eval.Descriptor, eval.ShortcutHint);
                if (score <= 0) continue;

                items.Add(new UnifiedSearchItem(
                    UnifiedSearchItemKind.Command,
                    eval.Descriptor.Title,
                    eval.Descriptor.Category,
                    ShortcutHint: eval.ShortcutHint,
                    CommandId: eval.Descriptor.Id,
                    IsEnabled: eval.Availability.CanExecute,
                    DisabledReason: eval.Availability.DisabledReason,
                    Score: eval.Availability.CanExecute ? score : Math.Max(1, score - 50)));
            }
        }

        Task<IReadOnlyList<SearchFileCandidate>>? filesTask = null;
        Task<IReadOnlyList<SearchSymbolCandidate>>? symbolsTask = null;

        if (scope is UnifiedSearchScope.All or UnifiedSearchScope.Files)
        {
            filesTask = SafeRunAsync(() => filesProvider(ct), "文件搜索", warnings, ct);
        }

        if (scope is UnifiedSearchScope.All or UnifiedSearchScope.Symbols)
        {
            symbolsTask = SafeRunAsync(() => symbolsProvider(query, ct), "符号搜索", warnings, ct);
        }

        if (filesTask is not null)
        {
            var files = await filesTask;
            ct.ThrowIfCancellationRequested();
            var seenRecentFiles = items
                .Where(i => i.Kind == UnifiedSearchItemKind.RecentFile && i.FilePath is not null)
                .Select(i => i.FilePath!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var file in files)
            {
                if (seenRecentFiles.Contains(file.FullPath)) continue;
                var score = ScoreMatch(query, file.FileName, file.RelativePath);
                if (score <= 0) continue;

                items.Add(new UnifiedSearchItem(
                    UnifiedSearchItemKind.File,
                    file.FileName,
                    file.RelativePath,
                    FilePath: file.FullPath,
                    Score: score));
            }
        }

        if (symbolsTask is not null)
        {
            var symbols = await symbolsTask;
            ct.ThrowIfCancellationRequested();
            foreach (var sym in symbols)
            {
                var score = ScoreMatch(query, sym.Name, sym.ContainerName ?? sym.RelativePath);
                if (score <= 0) continue;

                var subtitle = string.IsNullOrWhiteSpace(sym.ContainerName)
                    ? $"{sym.RelativePath}:{sym.Line}"
                    : $"{sym.ContainerName} · {sym.RelativePath}:{sym.Line}";

                items.Add(new UnifiedSearchItem(
                    UnifiedSearchItemKind.Symbol,
                    sym.Name,
                    subtitle,
                    FilePath: sym.FilePath,
                    Line: sym.Line,
                    Column: sym.Column,
                    Score: score + 10));
            }
        }
    }

    private static async Task<IReadOnlyList<T>> SafeRunAsync<T>(
        Func<Task<IReadOnlyList<T>>> action,
        string sourceLabel,
        List<string> warnings,
        CancellationToken ct)
    {
        try
        {
            return await action();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            if (!ct.IsCancellationRequested)
            {
                warnings.Add($"{sourceLabel}不可用：{ex.Message}");
            }

            return [];
        }
    }

    private static int ScoreCommand(string query, IdeCommandDescriptor descriptor, string? shortcutHint = null)
    {
        var best = ScoreMatch(query, descriptor.Title, $"{descriptor.Category} {descriptor.Id}");
        foreach (var kw in descriptor.Keywords)
        {
            var kwScore = ScoreSingle(query, kw);
            if (kwScore > 0)
            {
                best = Math.Max(best, kwScore - 15);
            }
        }

        // 支持按按键查找命令（如 F5、Ctrl+K、Ctrl+Shift+P）；按键命中略低于动作名精确匹配。
        if (!string.IsNullOrWhiteSpace(shortcutHint))
        {
            var hintScore = ScoreSingle(query, shortcutHint);
            if (hintScore > 0)
            {
                best = Math.Max(best, hintScore - 10);
            }
        }

        return best;
    }

    /// <summary>
    /// 轻量相关性打分：精确 > 前缀 > 子串 > 顺序子序列；主文本权重高于副文本。
    /// </summary>
    public static int ScoreMatch(string query, string primary, string? secondary = null)
    {
        var primaryScore = ScoreSingle(query, primary);
        if (primaryScore > 0) return primaryScore + 100;

        if (!string.IsNullOrEmpty(secondary))
        {
            var secondaryScore = ScoreSingle(query, secondary);
            if (secondaryScore > 0) return secondaryScore;
        }

        return 0;
    }

    private static int ScoreSingle(string query, string candidate)
    {
        if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(candidate)) return 0;

        if (string.Equals(candidate, query, StringComparison.OrdinalIgnoreCase))
        {
            return 400;
        }

        if (candidate.StartsWith(query, StringComparison.OrdinalIgnoreCase))
        {
            return 300 - Math.Min(50, candidate.Length - query.Length);
        }

        var idx = candidate.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            var boundaryBonus = idx > 0 && IsWordBoundary(candidate[idx - 1]) ? 40 : 0;
            return 200 + boundaryBonus - Math.Min(60, idx);
        }

        // 顺序字符子序列匹配（便于简拼如 "vts" 匹配 "ViewToggleSidebar"）
        var qi = 0;
        var consecutive = 0;
        var maxConsecutive = 0;
        for (var ci = 0; ci < candidate.Length && qi < query.Length; ci++)
        {
            if (char.ToLowerInvariant(candidate[ci]) == char.ToLowerInvariant(query[qi]))
            {
                qi++;
                consecutive++;
                if (consecutive > maxConsecutive) maxConsecutive = consecutive;
            }
            else
            {
                consecutive = 0;
            }
        }

        if (qi == query.Length)
        {
            return 80 + maxConsecutive * 10 - Math.Min(40, candidate.Length);
        }

        return 0;
    }

    private static bool IsWordBoundary(char c) => c is '/' or '\\' or '.' or '_' or '-' or ' ' or ':';

    public void Dispose()
    {
        lock (_ctsGate)
        {
            _activeCts?.Cancel();
            _activeCts?.Dispose();
            _activeCts = null;
        }
    }
}
