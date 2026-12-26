using System.Text.Json;
using Old8Lang.Tests.Shared.IO;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary><c>known-defects.json</c> 中一条按“用例 × 模式”登记的失败表现。</summary>
public sealed record KnownDefectEntry
{
    public required string DefectId { get; init; }
    public required string CaseId { get; init; }
    public required string Mode { get; init; }
    public required string Stage { get; init; }
    public required IReadOnlyList<string> FailureContains { get; init; }
    public string? AssertionId { get; init; }
}

/// <summary>
/// 已知缺陷登记。判定规则与 <c>conformance_report.py</c> 相同，使单独运行用例时也能发现未登记、
/// 失败表现变化和已修复的缺陷。
/// </summary>
public sealed class KnownDefectRegistry(IReadOnlyList<KnownDefectEntry> entries)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly Lazy<KnownDefectRegistry> DefaultInstance = new(() => Parse(File.ReadAllText(
        Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "known-defects.json"))));

    public static KnownDefectRegistry Default => DefaultInstance.Value;

    public static KnownDefectRegistry Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return new KnownDefectRegistry(
            document.RootElement.GetProperty("conformanceEntries").Deserialize<KnownDefectEntry[]>(JsonOptions) ?? []);
    }

    /// <summary>检查按模式登记缺陷的用例；其他用例不受影响。返回空列表表示失败表现与登记一致。</summary>
    public IReadOnlyList<string> Validate(ConformanceReport report)
    {
        var caseDef = report.Case;
        if (caseDef.KnownDefectModes.Count == 0 || report.IsSkippedEnvironment)
        {
            return [];
        }

        List<string> problems = [];
        foreach (var result in report.ModeResults.Where(r => caseDef.IsKnownDefectIn(r.Mode)))
        {
            var defectId = caseDef.DefectLinkFor(result.Mode);
            var label = $"{defectId} ({caseDef.CaseId} [{result.Mode}])";
            if (result.Passed)
            {
                problems.Add($"缺陷已修复，请移除 KnownDefect 与 known-defects.json 中的登记: {label}");
                continue;
            }

            KnownDefectEntry[] registered =
            [
                .. entries.Where(e => e.DefectId == defectId && e.CaseId == caseDef.CaseId &&
                                      e.Mode == result.Mode.ToString())
            ];
            if (registered.Length == 0)
            {
                problems.Add($"缺陷未登记到 known-defects.json 的 conformanceEntries: {label}");
            }
            else if (!registered.Any(entry => Matches(entry, result)))
            {
                problems.Add($"缺陷的失败表现与登记不一致: {label}");
            }
        }

        return problems;
    }

    private static bool Matches(KnownDefectEntry entry, ModeEvaluationResult result)
    {
        var reasons = string.Join("\n", result.FailureReasons);
        return entry.Stage == result.Execution.ActualStage.ToString() &&
               entry.FailureContains.Any(fragment => !string.IsNullOrWhiteSpace(fragment)) &&
               entry.FailureContains.All(fragment => reasons.Contains(fragment, StringComparison.Ordinal)) &&
               (string.IsNullOrEmpty(entry.AssertionId) || result.Assertions.Any(a =>
                   a.AssertionId == entry.AssertionId && a.Status == AssertionStatus.Failed));
    }
}
