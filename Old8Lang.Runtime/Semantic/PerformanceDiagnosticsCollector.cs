namespace Old8Lang.Semantic;

/// <summary>
/// 按需从只读静态结果收集性能提示。只做规范化、去重、稳定排序和降级，不实现后端规则。
/// 该入口不会执行脚本、加载插件、写缓存或修改 <see cref="StaticSemanticResult"/>。
/// </summary>
public static class PerformanceDiagnosticsCollector
{
    private const string FileNodeKind = "file";

    public static PerformanceDiagnosticReport Collect(PerformanceDiagnosticRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Enabled)
            return new PerformanceDiagnosticReport(request.Target, false, [], []);

        ArgumentNullException.ThrowIfNull(request.Files);

        var rules = (request.Rules ?? [])
            .OrderBy(rule => rule.Id, StringComparer.Ordinal)
            .ThenBy(rule => rule.GetType().FullName, StringComparer.Ordinal)
            .ToList();
        var orderedFiles = request.Files
            .Select(file => new NormalizedAnalysis(file, NormalizeUri(file.Uri)))
            .OrderBy(item => SortKey(item.Uri), StringComparer.Ordinal)
            .ThenBy(item => item.Analysis.Fingerprint, StringComparer.Ordinal)
            .ThenBy(item => item.Analysis.CacheKey, StringComparer.Ordinal)
            .ToList();

        var rawHints = new List<PerformanceHint>();
        var scopes = new Dictionary<string, ScopeAccumulator>(StringComparer.Ordinal);
        foreach (var item in orderedFiles)
            CollectFile(request.Target, item.Analysis, item.Uri, rules, rawHints, scopes);

        var hints = DeduplicateAndSort(rawHints);
        var coverage = scopes.Values
            .Select(scope => scope.Build())
            .OrderBy(scope => SortKey(scope.Uri), StringComparer.Ordinal)
            .ThenBy(scope => scope.Uri, StringComparer.Ordinal)
            .ToList();
        return new PerformanceDiagnosticReport(request.Target, true, hints, coverage);
    }

    private static void CollectFile(
        PerformanceDiagnosticTarget target,
        StaticSemanticResult analysis,
        string uri,
        List<IPerformanceHintRule> rules,
        List<PerformanceHint> rawHints,
        Dictionary<string, ScopeAccumulator> scopes)
    {
        if (!scopes.TryGetValue(uri, out var scope))
        {
            scope = new ScopeAccumulator(uri);
            scopes[uri] = scope;
        }

        var snapshot = analysis.Snapshot;
        if (snapshot is null || !snapshot.IsReady)
        {
            if (analysis.AnalysisNotes.Any(note => string.Equals(note, "parse failed", StringComparison.Ordinal)))
            {
                scope.Mark(PerformanceCoverageStatus.NotAnalyzed, "源码解析失败，仅保留原有诊断", rulesApplied: false);
                return;
            }

            AddUnknown(rawHints, target, uri, "file:missing-snapshot", "缺少完整语义快照，无法判断性能提示", "重新执行静态检查以生成完整快照");
            scope.Mark(PerformanceCoverageStatus.Limited, "语义快照不完整", rulesApplied: false);
            return;
        }

        if (analysis.HasErrors)
        {
            scope.Mark(PerformanceCoverageStatus.NotAnalyzed, "源码存在错误，仅保留原有诊断", rulesApplied: false);
            return;
        }

        if (!snapshot.Project.TypeInference.Enabled)
        {
            if (analysis.TypeCheck.Level == TypeCheckLevel.Dynamic)
            {
                AddUnknown(rawHints, target, uri, "file:type-inference-disabled:dynamic", "当前检查级别未提供类型证据", "使用 --type-check checked 重试");
                scope.Mark(PerformanceCoverageStatus.Limited, "当前检查级别未提供类型证据", rulesApplied: false);
            }
            else
            {
                AddUnknown(rawHints, target, uri, "file:type-inference-disabled", "类型推断未启用，无法判断性能提示", "启用类型推断后重试");
                scope.Mark(PerformanceCoverageStatus.Limited, "类型推断未启用", rulesApplied: false);
            }

            return;
        }

        var limitations = new List<string>();
        if (analysis.ExternalModules.Count > 0)
        {
            var modules = string.Join(", ", analysis.ExternalModules.OrderBy(module => module, StringComparer.Ordinal));
            AddUnknown(rawHints, target, uri, "file:external-modules", $"存在未分析的外部模块：{modules}；仅对本地可证明事实给出提示", null);
            limitations.Add("存在未分析的外部模块");
        }

        if (rules.Count == 0)
        {
            AddUnknown(rawHints, target, uri, "file:no-rules", "当前目标后端尚未提供纯判定规则，无法判断性能提示", null);
            scope.Mark(
                PerformanceCoverageStatus.Limited,
                string.Join("；", limitations.Append("当前目标后端尚未提供纯判定规则")),
                rulesApplied: false);
            return;
        }

        var rulesApplied = false;
        var ruleFailed = false;
        var context = new PerformanceHintContext(target, analysis);
        foreach (var rule in rules)
        {
            try
            {
                var produced = rule.Evaluate(context);
                if (produced is null)
                    throw new InvalidOperationException("规则返回 null。");

                rulesApplied = true;
                foreach (var hint in produced)
                {
                    if (hint is null || hint.Target != target) continue;
                    rawHints.Add(hint);
                    if (string.Equals(hint.ReasonId, PerformanceReasonIds.Insufficient, StringComparison.Ordinal) &&
                        string.Equals(hint.NodeKind, FileNodeKind, StringComparison.Ordinal) &&
                        !string.IsNullOrWhiteSpace(hint.Detail))
                    {
                        limitations.Add(hint.Detail);
                    }
                }
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                ruleFailed = true;
                var ruleName = string.IsNullOrWhiteSpace(rule.Id) ? rule.GetType().Name : rule.Id;
                AddUnknown(rawHints, target, uri, "file:rule-failed:" + ruleName, $"性能提示规则 '{ruleName}' 执行失败，报告不完整", null);
                limitations.Add($"规则 '{ruleName}' 执行失败");
            }
        }

        if (ruleFailed || limitations.Count > 0)
        {
            scope.Mark(
                PerformanceCoverageStatus.Limited,
                string.Join("；", limitations.Distinct(StringComparer.Ordinal)),
                rulesApplied);
            return;
        }

        scope.Mark(PerformanceCoverageStatus.Complete, "已分析", rulesApplied);
    }

    private static void AddUnknown(
        List<PerformanceHint> hints,
        PerformanceDiagnosticTarget target,
        string uri,
        string subjectId,
        string detail,
        string? advice)
    {
        hints.Add(new PerformanceHint(
            target,
            uri,
            new SemanticSourceSpan(uri, 1, 0, 1, 0),
            subjectId,
            PerformanceReasonIds.Insufficient,
            PerformanceHintEvidenceKind.Unknown,
            detail,
            advice,
            FileNodeKind));
    }

    private static List<PerformanceHint> DeduplicateAndSort(List<PerformanceHint> hints)
    {
        var unique = new Dictionary<string, PerformanceHint>(StringComparer.Ordinal);
        foreach (var raw in hints)
        {
            var hint = NormalizeHint(raw);
            var key = DedupKey(hint);
            if (!unique.TryGetValue(key, out var existing) || Prefer(hint, existing))
                unique[key] = hint;
        }

        return [.. unique.Values
            .OrderBy(hint => SortKey(hint.Uri), StringComparer.Ordinal)
            .ThenBy(hint => hint.Uri, StringComparer.Ordinal)
            .ThenBy(hint => hint.Range.Line)
            .ThenBy(hint => hint.Range.Column)
            .ThenBy(hint => hint.Range.EndLine)
            .ThenBy(hint => hint.Range.EndColumn)
            .ThenBy(hint => hint.SubjectId ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(hint => hint.ReasonId, StringComparer.Ordinal)
            .ThenBy(hint => hint.Target)
            .ThenBy(hint => hint.NodeKind ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(hint => (int)hint.EvidenceKind)
            .ThenBy(hint => hint.Detail, StringComparer.Ordinal)
            .ThenBy(hint => hint.Advice ?? string.Empty, StringComparer.Ordinal)];
    }

    private static PerformanceHint NormalizeHint(PerformanceHint hint)
    {
        var uri = NormalizeUri(hint.Uri);
        var range = hint.Range is null
            ? new SemanticSourceSpan(uri, 1, 0, 1, 0)
            : hint.Range.Uri == uri
                ? hint.Range
                : hint.Range with { Uri = uri };
        var subjectId = string.IsNullOrWhiteSpace(hint.SubjectId) ? null : hint.SubjectId;
        var nodeKind = string.IsNullOrWhiteSpace(hint.NodeKind) ? null : hint.NodeKind;
        return hint with
        {
            Uri = uri,
            Range = range,
            SubjectId = subjectId,
            NodeKind = nodeKind
        };
    }

    private static string DedupKey(PerformanceHint hint)
    {
        var subject = hint.SubjectId is not null ? "id:" + hint.SubjectId : "node:" + (hint.NodeKind ?? string.Empty);
        return $"{hint.Target}\u001f{hint.Uri}\u001f{hint.Range.Line}:{hint.Range.Column}:{hint.Range.EndLine}:{hint.Range.EndColumn}\u001f{subject}\u001f{hint.ReasonId}";
    }

    private static bool Prefer(PerformanceHint candidate, PerformanceHint existing)
    {
        var rank = EvidenceRank(candidate.EvidenceKind).CompareTo(EvidenceRank(existing.EvidenceKind));
        if (rank != 0) return rank > 0;
        var detail = string.CompareOrdinal(candidate.Detail, existing.Detail);
        if (detail != 0) return detail < 0;
        var advice = string.CompareOrdinal(candidate.Advice ?? string.Empty, existing.Advice ?? string.Empty);
        if (advice != 0) return advice < 0;
        return string.CompareOrdinal(candidate.NodeKind ?? string.Empty, existing.NodeKind ?? string.Empty) < 0;
    }

    private static int EvidenceRank(PerformanceHintEvidenceKind kind) => kind switch
    {
        PerformanceHintEvidenceKind.BackendRule => 3,
        PerformanceHintEvidenceKind.Declaration => 2,
        PerformanceHintEvidenceKind.Inference => 1,
        _ => 0
    };

    private static string NormalizeUri(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return string.Empty;
        var trimmed = uri.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed) && parsed.IsFile)
        {
            try
            {
                return new Uri(parsed.LocalPath).AbsoluteUri;
            }
            catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException or PathTooLongException)
            {
                return trimmed;
            }
        }

        return trimmed;
    }

    private static string SortKey(string uri)
    {
        var normalized = NormalizeUri(uri);
        if (Uri.TryCreate(normalized, UriKind.Absolute, out var parsed) && parsed.IsFile)
            return parsed.LocalPath.Replace('\\', '/');
        return normalized;
    }

    private sealed class ScopeAccumulator(string uri)
    {
        private readonly string _uri = uri;
        private readonly SortedSet<string> _details = new(StringComparer.Ordinal);
        private PerformanceCoverageStatus _status = PerformanceCoverageStatus.Complete;
        private bool _marked;
        private bool _rulesApplied;

        public void Mark(PerformanceCoverageStatus status, string detail, bool rulesApplied)
        {
            if (!_marked || StatusPriority(status) > StatusPriority(_status))
                _status = status;
            _marked = true;
            if (!string.IsNullOrWhiteSpace(detail))
                _details.Add(detail);
            _rulesApplied |= rulesApplied;
        }

        public PerformanceCoverageScope Build() =>
            new(_uri, _status, string.Join("；", _details), _rulesApplied);

        private static int StatusPriority(PerformanceCoverageStatus status) => status switch
        {
            PerformanceCoverageStatus.NotAnalyzed => 2,
            PerformanceCoverageStatus.Limited => 1,
            _ => 0
        };
    }

    private sealed record NormalizedAnalysis(StaticSemanticResult Analysis, string Uri);
}
