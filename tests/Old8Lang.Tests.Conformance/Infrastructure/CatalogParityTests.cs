using System.Text.Json;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.LangParser;
using Old8Lang.Tests.Shared.IO;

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

                var hasBoundary = applicable.Any(dimension =>
                    dimension.Contains("boundary", StringComparison.OrdinalIgnoreCase) ||
                    dimension.Contains("edge", StringComparison.OrdinalIgnoreCase)) ||
                    excluded.Contains("boundary");
                var hasNegative = applicable.Any(dimension =>
                    dimension.Contains("negative", StringComparison.OrdinalIgnoreCase) ||
                    dimension.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                    dimension.Contains("invalid", StringComparison.OrdinalIgnoreCase)) ||
                    excluded.Contains("negative");

                if (!hasBoundary) missing.Add($"{catalogName}/{id}: 缺少 boundary 维度或显式豁免理由");
                if (!hasNegative) missing.Add($"{catalogName}/{id}: 缺少 negative 维度或显式豁免理由");
            }
        }

        Assert.Equal(string.Empty, string.Join("\n", missing.Take(40)));
    }
}
