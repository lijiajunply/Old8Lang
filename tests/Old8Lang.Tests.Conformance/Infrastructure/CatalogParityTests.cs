using System.Text.Json;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 注册完整性反射对账门禁：运行时注册的全局函数、实例方法、词法关键字必须都登记在清单中。
/// </summary>
[Trait("Category", "Conformance")]
public class CatalogParityTests
{
    private static (HashSet<string> Names, HashSet<string> Aliases, string RawText) LoadApiCatalog()
    {
        var path = Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "api-catalog.json");
        var raw = File.ReadAllText(path);
        using var document = JsonDocument.Parse(raw);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var aliases = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.GetProperty("entries").EnumerateArray())
        {
            if (entry.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } value)
            {
                names.Add(value);
            }
            if (entry.TryGetProperty("aliases", out var aliasArray) && aliasArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var alias in aliasArray.EnumerateArray())
                {
                    if (alias.GetString() is { Length: > 0 } aliasValue)
                    {
                        aliases.Add(aliasValue);
                    }
                }
            }
        }
        return (names, aliases, raw);
    }

    [Fact]
    public void RegisteredGlobalFunctions_AreCatalogued()
    {
        GlobalFunctionInitializer.EnsureInitialized();
        var (names, aliases, _) = LoadApiCatalog();
        var known = names.Concat(aliases).ToHashSet(StringComparer.Ordinal);
        var missing = GlobalFunctionRegistry.Instance.GetAllFunctionNames()
            .Where(name => !name.StartsWith("__old8_", StringComparison.Ordinal))
            .Where(name => !known.Contains(name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.Empty(missing);
    }

    [Fact]
    public void RegisteredInstanceMethods_AreCatalogued()
    {
        InstanceMethodInitializer.EnsureInitialized();
        var (names, aliases, _) = LoadApiCatalog();
        var known = names.Concat(aliases).ToHashSet(StringComparer.Ordinal);
        var registry = InstanceMethodRegistry.Instance;
        var registered = registry.GetRegisteredTypes()
            .SelectMany(registry.GetMethodNames)
            .ToHashSet(StringComparer.Ordinal);
        var missing = registered.Where(name => !known.Contains(name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.Empty(missing);
    }

    [Fact]
    public void RegisteredKeywords_AreCatalogued()
    {
        var path = Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "syntax-catalog.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        Assert.True(document.RootElement.TryGetProperty("keywordSpellings", out var keywords));
        var catalogued = keywords.EnumerateArray().Select(item => item.GetString() ?? "")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var expected = Enum.GetNames<KeywordType>()
            .Select(name => name == "IsNot" ? "is not" : name.ToLowerInvariant())
            .Concat(ContextualKeywordRegistry.Definitions.Select(definition => definition.Spelling))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        catalogued.IntersectWith(expected);
        Assert.Equal(expected.OrderBy(x => x, StringComparer.Ordinal), catalogued.OrderBy(x => x, StringComparer.Ordinal));
     }

    [Fact]
    public void CatalogEntries_HaveBoundaryAndNegativeDimensionsOrExclusionAnchor()
    {
        var missing = new List<string>();
        foreach (var catalogName in new[] { "syntax", "api" })
        {
            var path = Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", $"{catalogName}-catalog.json");
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var entry in document.RootElement.GetProperty("entries").EnumerateArray())
            {
                var id = entry.GetProperty("id").GetString() ?? "<missing>";
                var applicable = entry.TryGetProperty("applicableDimensions", out var dimensions)
                    ? dimensions.EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToArray()
                    : [];
                var excluded = entry.TryGetProperty("excludedDimensions", out var exclusions)
                    ? exclusions.EnumerateObject()
                        .Where(property => property.Value.ValueKind == JsonValueKind.String &&
                                           !string.IsNullOrWhiteSpace(property.Value.GetString()))
                        .Select(property => property.Name)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : [];

                foreach (var property in entry.TryGetProperty("excludedDimensions", out var exclusionProperties)
                             ? exclusionProperties.EnumerateObject()
                             : Enumerable.Empty<JsonProperty>())
                {
                    var reason = property.Value.ValueKind == JsonValueKind.String
                        ? property.Value.GetString() ?? string.Empty
                        : string.Empty;
                    if (reason.Contains("已映射契约用例按同族能力覆盖", StringComparison.Ordinal) ||
                        reason.Contains("所属入口的既有错误/类型契约承担", StringComparison.Ordinal))
                    {
                        missing.Add($"{catalogName}/{id}: 禁止使用模板化维度豁免理由");
                    }
                    if (reason.Length is > 0 and < 12)
                    {
                        missing.Add($"{catalogName}/{id}: 豁免理由过短，缺少可审计依据");
                    }
                    if (reason.Contains($"{id}-N1", StringComparison.Ordinal) ||
                        reason.Contains($"{id}-E1", StringComparison.Ordinal))
                    {
                        missing.Add($"{catalogName}/{id}: 豁免理由不得用同一入口正向/N1 用例替代边界或负例");
                    }
                }

                var hasBoundary = excluded.Contains("boundary") ||
                    applicable.Any(dimension => dimension != "normal");
                var hasNegative = applicable.Any(dimension =>
                    dimension.Contains("negative", StringComparison.OrdinalIgnoreCase) ||
                    dimension.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                    dimension.Contains("invalid", StringComparison.OrdinalIgnoreCase)) ||
                    excluded.Any(dimension =>
                        dimension.Contains("negative", StringComparison.OrdinalIgnoreCase) ||
                        dimension.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                        dimension.Contains("invalid", StringComparison.OrdinalIgnoreCase));

                if (!hasBoundary) missing.Add($"{catalogName}/{id}: 缺少 boundary 维度或显式豁免理由");
                if (!hasNegative) missing.Add($"{catalogName}/{id}: 缺少 negative 维度或显式豁免理由");
            }
        }

        Assert.Equal(string.Empty, string.Join("\n", missing.Take(40)));
    }

    [Fact]
    public void PersistedIlVerificationGaps_MigratedBridgeRequiresExactCaseIdRegistration()
    {
        Assert.False(PersistedIlVerificationGaps.ShouldSkip("MIGRATED-Il-UNREGISTERED-CASE"));
        Assert.Contains(PersistedIlVerificationGaps.CaseIds,
            caseId => caseId.StartsWith("MIGRATED-Il-", StringComparison.Ordinal));
        Assert.True(PersistedIlVerificationGaps.IsKnownVerificationFailure(
            "IL_VERIFICATION_FAILED: <compile>: Object reference not set to an instance of an object."));
        Assert.False(PersistedIlVerificationGaps.IsKnownVerificationFailure(
            "IL_VERIFICATION_FAILED: <compile>: Unregistered new failure shape."));
    }

    [Fact]
    public void PersistedIlVerificationGaps_AreSingleSourcedFromKnownDefects()
    {
        var path = Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "known-defects.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var catalogGaps = document.RootElement.GetProperty("persistedIlVerificationGaps")
            .EnumerateArray()
            .Select(entry => entry.GetProperty("caseId").GetString())
            .Where(caseId => !string.IsNullOrWhiteSpace(caseId))
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(catalogGaps);
        Assert.Equal(catalogGaps.OrderBy(x => x, StringComparer.Ordinal),
            PersistedIlVerificationGaps.CaseIds.OrderBy(x => x, StringComparer.Ordinal));
    }
}
