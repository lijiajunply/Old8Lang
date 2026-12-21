using System.Text.Json;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 读取并校验 Conformance/Catalog 下的语法与 API 清单，防止悬空映射或空清单。
/// </summary>
public sealed class CatalogRegistry
{
    public IReadOnlySet<string> FeatureIds { get; }
    public IReadOnlySet<string> ApiIds { get; }

    public CatalogRegistry(IReadOnlySet<string> featureIds, IReadOnlySet<string> apiIds)
    {
        FeatureIds = featureIds;
        ApiIds = apiIds;
    }

    private static readonly Lazy<CatalogRegistry> DefaultInstance = new(LoadDefault);

    public static CatalogRegistry Default => DefaultInstance.Value;

    public bool HasFeature(string id) => FeatureIds.Contains(id);
    public bool HasApi(string id) => ApiIds.Contains(id);

    public IReadOnlyList<string> ValidateCaseReferences(ConformanceCase caseDef)
    {
        List<string> errors = [];

        if (FeatureIds.Count == 0)
        {
            errors.Add("语法清单为空（0 项），无法验证 FeatureIds。");
        }

        if (ApiIds.Count == 0)
        {
            errors.Add("API 清单为空（0 项），无法验证 ApiIds。");
        }

        foreach (var featureId in caseDef.FeatureIds)
        {
            if (!FeatureIds.Contains(featureId))
            {
                errors.Add($"用例 '{caseDef.CaseId}' 引用了不存在的 FeatureId: '{featureId}'。");
            }
        }

        foreach (var apiId in caseDef.ApiIds)
        {
            if (!ApiIds.Contains(apiId))
            {
                errors.Add($"用例 '{caseDef.CaseId}' 引用了不存在的 ApiId: '{apiId}'。");
            }
        }

        return errors;
    }

    public static CatalogRegistry LoadFromDirectory(string catalogDirectory)
    {
        var syntaxPath = Path.Combine(catalogDirectory, "syntax-catalog.json");
        var apiPath = Path.Combine(catalogDirectory, "api-catalog.json");

        if (!File.Exists(syntaxPath))
        {
            throw new FileNotFoundException($"找不到语法清单文件: {syntaxPath}", syntaxPath);
        }

        if (!File.Exists(apiPath))
        {
            throw new FileNotFoundException($"找不到 API 清单文件: {apiPath}", apiPath);
        }

        return new CatalogRegistry(
            ReadIds(syntaxPath),
            ReadIds(apiPath));
    }

    private static CatalogRegistry LoadDefault()
    {
        var catalogDir = LocateCatalogDirectory();
        return LoadFromDirectory(catalogDir);
    }

    private static string LocateCatalogDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var sharedCatalog = Path.Combine(dir.FullName, "tests", "Catalog");
            if (Directory.Exists(sharedCatalog))
            {
                return sharedCatalog;
            }

            var candidate = Path.Combine(dir.FullName, "Old8Lang.Tests", "Conformance", "Catalog");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            var directCandidate = Path.Combine(dir.FullName, "Conformance", "Catalog");
            if (Directory.Exists(directCandidate))
            {
                return directCandidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("无法从当前运行目录向上定位 Old8Lang.Tests/Conformance/Catalog 目录。");
    }

    private static HashSet<string> ReadIds(string jsonPath)
    {
        using var stream = File.OpenRead(jsonPath);
        using var doc = JsonDocument.Parse(stream);

        HashSet<string> ids = new(StringComparer.Ordinal);
        if (!doc.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
        {
            return ids;
        }

        foreach (var entry in entries.EnumerateArray())
        {
            if (entry.TryGetProperty("id", out var idProp) && idProp.GetString() is { Length: > 0 } id)
            {
                ids.Add(id);
            }
        }

        return ids;
    }
}
