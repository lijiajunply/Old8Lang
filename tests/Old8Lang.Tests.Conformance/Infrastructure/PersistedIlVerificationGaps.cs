using System.Text.Json;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// PersistedIlCompiler 尚未支持的持久化 IL 编译/校验缺口（精确 CaseId）。
/// 唯一真相源为 tests/Catalog/known-defects.json#persistedIlVerificationGaps；
/// 真实 ILVerify 已在可持久化编译的 Conformance IL 用例上默认启用。
/// </summary>
public static class PersistedIlVerificationGaps
{
    private static readonly Lazy<HashSet<string>> CasesLazy = new(LoadCases);
    private static readonly Lazy<IReadOnlyList<string>> KnownFailureFragmentsLazy = new(LoadKnownFragments);

    public static IReadOnlySet<string> CaseIds => CasesLazy.Value;

    public static IReadOnlyList<string> KnownFailureFragments => KnownFailureFragmentsLazy.Value;

    public static bool IsKnownVerificationFailure(string message)
    {
        var marker = "IL_VERIFICATION_FAILED:";
        var index = message.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            return false;
        }

        var detail = message[(index + marker.Length)..].Trim();
        return KnownFailureFragments.Any(fragment =>
            detail.StartsWith(fragment, StringComparison.Ordinal) ||
            fragment.StartsWith(detail, StringComparison.Ordinal));
    }

    public static bool ShouldSkip(string caseId) => CasesLazy.Value.Contains(caseId);

    private static HashSet<string> LoadCases()
    {
        var path = Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "known-defects.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (!document.RootElement.TryGetProperty("persistedIlVerificationGaps", out var gaps) ||
            gaps.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException(
                $"known-defects.json 缺少 persistedIlVerificationGaps 数组: {path}");
        }

        var cases = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in gaps.EnumerateArray())
        {
            var caseId = entry.GetProperty("caseId").GetString();
            if (string.IsNullOrWhiteSpace(caseId))
            {
                throw new InvalidOperationException($"known-defects.json 存在空 caseId 条目: {path}");
            }

            if (!cases.Add(caseId))
            {
                throw new InvalidOperationException($"known-defects.json 存在重复 persistedIlVerificationGaps: {caseId}");
            }
        }

        return cases;
    }

    private static IReadOnlyList<string> LoadKnownFragments()
    {
        var path = Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "known-defects.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var fragments = new List<string>();
        var marker = "IL_VERIFICATION_FAILED:";
        foreach (var entry in document.RootElement.GetProperty("persistedIlVerificationGaps").EnumerateArray())
        {
            var reason = entry.GetProperty("reason").GetString() ?? string.Empty;
            var index = reason.IndexOf(marker, StringComparison.Ordinal);
            if (index >= 0)
            {
                fragments.Add(reason[(index + marker.Length)..].Trim());
            }
        }

        return fragments;
    }
}
