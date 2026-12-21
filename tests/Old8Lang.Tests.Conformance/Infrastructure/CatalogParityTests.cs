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
}
