using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Ide.Core.Ui;

/// <summary>桌面端记录的语言服务能力快照，用于功能开关与降级提示。</summary>
public sealed record LspCapabilitySnapshot(
    bool InlayHints,
    bool DocumentHighlights,
    bool FoldingRanges,
    bool DocumentLinks,
    bool SelectionRanges,
    bool SemanticTokens,
    bool CallHierarchy,
    bool TypeHierarchy)
{
    public static LspCapabilitySnapshot None { get; } = new(false, false, false, false, false, false, false, false);

    public bool HasAny => InlayHints || DocumentHighlights || FoldingRanges || DocumentLinks ||
                          SelectionRanges || SemanticTokens || CallHierarchy || TypeHierarchy;

    public static LspCapabilitySnapshot FromClient(LspClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        return new LspCapabilitySnapshot(
            client.SupportsCapability("inlayHintProvider"),
            client.SupportsCapability("documentHighlightProvider"),
            client.SupportsCapability("foldingRangeProvider"),
            client.SupportsCapability("documentLinkProvider"),
            client.SupportsCapability("selectionRangeProvider"),
            client.SupportsCapability("semanticTokensProvider"),
            client.SupportsCapability("callHierarchyProvider"),
            client.SupportsCapability("typeHierarchyProvider"));
    }

    public static LspCapabilitySnapshot FromServerCapabilities(IEnumerable<string> capabilityNames)
    {
        var set = new HashSet<string>(capabilityNames ?? [], StringComparer.OrdinalIgnoreCase);
        return new LspCapabilitySnapshot(
            set.Contains("inlayHintProvider") || set.Contains("inlayHint"),
            set.Contains("documentHighlightProvider") || set.Contains("documentHighlight"),
            set.Contains("foldingRangeProvider") || set.Contains("foldingRange"),
            set.Contains("documentLinkProvider") || set.Contains("documentLink"),
            set.Contains("semanticTokensProvider") || set.Contains("semanticTokens"),
            set.Contains("selectionRangeProvider") || set.Contains("selectionRange"),
            set.Contains("callHierarchyProvider") || set.Contains("callHierarchy"),
            set.Contains("typeHierarchyProvider") || set.Contains("typeHierarchy"));
    }
}

/// <summary>某个文档版本对应的编辑器装饰快照；版本不匹配即视为过期，不应用到当前缓冲。</summary>
public sealed record DocumentDecorationSnapshot(
    string FilePath,
    int DocumentVersion,
    IReadOnlyList<LspInlayHint> InlayHints,
    IReadOnlyList<LspDocumentHighlight> Highlights,
    IReadOnlyList<LspRange> SelectionRanges,
    IReadOnlyList<LspFoldingRange> FoldingRanges,
    IReadOnlyList<LspDocumentLink> Links,
    IReadOnlyList<LspSemanticToken> SemanticTokens,
    VisibleRange? VisibleRange)
{
    public static DocumentDecorationSnapshot Empty(string filePath, int documentVersion) =>
        new(filePath, documentVersion, [], [], [], [], [], [], null);

    public bool Matches(string filePath, int documentVersion) =>
        string.Equals(FilePath, filePath, StringComparison.OrdinalIgnoreCase) &&
        DocumentVersion == documentVersion;
}

/// <summary>语义令牌调色板：根据令牌类型/修饰符映射前景色，未启用时返回 null 由编辑器回落到语法着色。</summary>
public static class SemanticTokenPalette
{
    public static readonly IReadOnlyDictionary<string, string> DefaultColors =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["namespace"] = "#4EC9B0",
            ["type"] = "#4EC9B0",
            ["class"] = "#4EC9B0",
            ["enum"] = "#4EC9B0",
            ["interface"] = "#4EC9B0",
            ["struct"] = "#4EC9B0",
            ["typeParameter"] = "#4EC9B0",
            ["parameter"] = "#9CDCFE",
            ["variable"] = "#9CDCFE",
            ["property"] = "#9CDCFE",
            ["enumMember"] = "#4FC1FF",
            ["event"] = "#4FC1FF",
            ["function"] = "#DCDCAA",
            ["method"] = "#DCDCAA",
            ["macro"] = "#DCDCAA",
            ["keyword"] = "#569CD6",
            ["modifier"] = "#569CD6",
            ["comment"] = "#6A9955",
            ["string"] = "#CE9178",
            ["number"] = "#B5CEA8",
            ["regexp"] = "#D16969",
            ["operator"] = "#D4D4D4",
            ["decorator"] = "#DCDCAA"
        };

    public static string? ResolveColor(LspSemanticToken token, bool enabled, bool highContrast = false)
    {
        if (!enabled) return null;
        if (highContrast)
        {
            return token.Modifiers != 0 ? "#FFFFFF" : "#F2F2F2";
        }

        var typeName = token.TypeName;
        if (string.IsNullOrWhiteSpace(typeName) && token.TokenType >= 0)
        {
            typeName = token.TokenType switch
            {
                0 => "namespace",
                1 => "type",
                2 => "class",
                3 => "enum",
                4 => "interface",
                5 => "struct",
                6 => "typeParameter",
                7 => "parameter",
                8 => "variable",
                9 => "property",
                10 => "enumMember",
                11 => "event",
                12 => "function",
                13 => "method",
                14 => "macro",
                15 => "keyword",
                _ => "variable"
            };
        }

        return typeName is not null && DefaultColors.TryGetValue(typeName, out var color) ? color : null;
    }
}

/// <summary>项目检查的问题条目（带根与来源信息，供桌面问题面板过滤）。</summary>
public sealed record ProjectInspectionIssue(
    string RootDirectory,
    string FilePath,
    int Line,
    int Column,
    int Severity,
    string Message,
    string? Code,
    string? Source);

public sealed record ProjectInspectionSummary(
    string RootDirectory,
    string? SnapshotId,
    int Scanned,
    int Analyzed,
    int Skipped,
    int Failed,
    int Pending,
    int Total,
    bool IsPartial,
    bool IsCancelled)
{
    public string Describe(string mode) =>
        $"检查了 {Analyzed}/{Total} 个文件（{mode}）" +
        (Failed > 0 ? $"，{Failed} 个无法读取" : "") +
        (Skipped > 0 ? $"，{Skipped} 个因预算跳过" : "") +
        (Pending > 0 ? $"，{Pending} 个待检查" : "") +
        (IsCancelled ? "，已取消" : IsPartial ? "，部分完成" : "");
}

/// <summary>
/// 按项目根保存最近一次完整项目检查结果；打开缓冲优先，因此查询时排除当前打开的文件，
/// 根/模式变化与重新检查均以整根替换，删除文件只移除该文件条目。
/// </summary>
public sealed class ProjectInspectionStore
{
    private readonly Dictionary<string, ProjectInspectionRootState> _byRoot = new(
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);

    private sealed record ProjectInspectionRootState(
        ProjectInspectionSummary Summary,
        IReadOnlyList<ProjectInspectionIssue> Issues,
        IReadOnlyList<(string FilePath, string Reason)> Skipped,
        IReadOnlyList<(string FilePath, string Reason)> Failed);

    public IReadOnlyList<ProjectInspectionSummary> Summaries => _byRoot.Values.Select(state => state.Summary).ToList();

    public ProjectInspectionSummary? GetSummary(string rootDirectory) =>
        _byRoot.TryGetValue(NormalizeRoot(rootDirectory), out var state) ? state.Summary : null;

    public IReadOnlyList<(string FilePath, string Reason)> GetUninspected(string rootDirectory)
    {
        if (!_byRoot.TryGetValue(NormalizeRoot(rootDirectory), out var state)) return [];
        return state.Skipped.Concat(state.Failed).ToList();
    }

    public IReadOnlyList<ProjectInspectionIssue> GetAllIssues() =>
        _byRoot.Values.SelectMany(state => state.Issues).ToList();

    public IReadOnlyList<ProjectInspectionIssue> GetIssues(string rootDirectory) =>
        _byRoot.TryGetValue(NormalizeRoot(rootDirectory), out var state) ? state.Issues : [];

    public void ReplaceRoot(string rootDirectory, LspProjectInspectionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var root = NormalizeRoot(rootDirectory);
        var issues = new List<ProjectInspectionIssue>();
        foreach (var file in result.Issues ?? [])
        {
            var filePath = LspClient.FromDocumentUri(file.Uri);
            foreach (var diagnostic in file.Diagnostics ?? [])
            {
                issues.Add(new ProjectInspectionIssue(
                    root,
                    filePath,
                    diagnostic.Range.Start.Line + 1,
                    diagnostic.Range.Start.Character + 1,
                    diagnostic.Severity,
                    diagnostic.Message,
                    diagnostic.Code,
                    diagnostic.Source));
            }
        }

        _byRoot[root] = new ProjectInspectionRootState(
            new ProjectInspectionSummary(
                root,
                result.SnapshotId,
                result.Scanned,
                result.Analyzed,
                result.Skipped,
                result.Failed,
                result.Pending,
                result.Total,
                result.IsPartial,
                result.IsCancelled),
            issues,
            (result.SkippedFiles ?? []).Select(item => (LspClient.FromDocumentUri(item.Uri), item.Reason)).ToList(),
            (result.FailedFiles ?? []).Select(item => (LspClient.FromDocumentUri(item.Uri), item.Reason)).ToList());
    }

    public void ClearRoot(string rootDirectory) => _byRoot.Remove(NormalizeRoot(rootDirectory));

    public void ClearAll() => _byRoot.Clear();

    public void RemoveFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        foreach (var pair in _byRoot.ToList())
        {
            var state = pair.Value;
            var remaining = state.Issues
                .Where(issue => !string.Equals(issue.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (remaining.Count == state.Issues.Count) continue;
            _byRoot[pair.Key] = state with { Issues = remaining };
        }
    }

    /// <summary>打开缓冲拥有诊断：返回不属于任一打开缓冲的项目检查问题。</summary>
    public IReadOnlyList<ProjectInspectionIssue> GetEffectiveIssues(IEnumerable<string> openFilePaths)
    {
        var open = new HashSet<string>(
            (openFilePaths ?? []).Where(path => !string.IsNullOrWhiteSpace(path)),
            StringComparer.OrdinalIgnoreCase);
        return GetAllIssues().Where(issue => !open.Contains(issue.FilePath)).ToList();
    }

    public static bool MatchesProblemFilter(
        string severity,
        string? source,
        string filePath,
        string? filterSeverity,
        string? filterSource,
        string? filterProject,
        string? projectRoot)
    {
        if (!string.IsNullOrEmpty(filterSeverity) && filterSeverity != "全部" &&
            !string.Equals(severity, filterSeverity, StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(filterSource) && filterSource != "全部" &&
            !string.Equals(source ?? "", filterSource, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(filterProject) && filterProject != "全部")
        {
            var root = projectRoot ?? "";
            if (!string.Equals(Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                    filterProject, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(root, filterProject, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return !string.IsNullOrWhiteSpace(filePath);
    }

    private static string NormalizeRoot(string rootDirectory)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory)) return "";
        try
        {
            return Path.GetFullPath(rootDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return rootDirectory.Trim();
        }
    }
}
