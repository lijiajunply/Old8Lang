using System.Collections;
using System.Reflection;
using System.Text.Json;
using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance;

/// <summary>
/// 把已编译套件中的逻辑用例落盘为本轮计划清单，并校验场景清单没有陈旧或悬空映射。
/// 仅统计引用了语法/API 清单条目的用例；P1/P4 等自造 FeatureId 的用例不进入覆盖分母。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P5Gate")]
public class ScenarioInventoryTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    [Fact]
    public void CatalogBoundCases_MatchScenarioCatalog()
    {
        var inventory = CollectInventory();
        Assert.NotEmpty(inventory.Cases);
        WriteInventory(inventory);

        var catalogPath = Path.Combine(LocateCatalogDirectory(), "scenario-catalog.json");
        Assert.True(File.Exists(catalogPath),
            $"缺少场景清单 {catalogPath}；请先运行 dotnet test --filter ScenarioInventoryTests 生成 inventory，" +
            "再运行 changes/2026-12-08-测试体系重构方案/update-scenario-catalog.py。");

        using var document = JsonDocument.Parse(File.ReadAllText(catalogPath));
        var scenarioIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.GetProperty("entries").EnumerateArray())
        {
            foreach (var scenario in entry.GetProperty("scenarios").EnumerateArray())
            {
                scenarioIds.Add(scenario.GetProperty("id").GetString()!);
            }

            if (!entry.TryGetProperty("extraScenarios", out var extras))
            {
                continue;
            }

            foreach (var extra in extras.EnumerateArray())
            {
                scenarioIds.Add(extra.GetProperty("id").GetString()!);
            }
        }

        Assert.NotEmpty(scenarioIds);

        var missing = new List<string>();
        foreach (var caseDef in inventory.Cases)
        {
            foreach (var scenarioId in caseDef.ScenarioIds)
            {
                if (!scenarioIds.Contains(scenarioId))
                {
                    missing.Add($"{caseDef.CaseId} -> {scenarioId}");
                }
            }
        }

        Assert.True(missing.Count == 0,
            "场景清单缺少以下映射，请重新生成 scenario-catalog.json：\n" + string.Join("\n", missing.Take(40)));

        WriteInventory(inventory);
    }

    private static ScenarioInventory CollectInventory()
    {
        var registry = CatalogRegistry.Default;
        var byCaseId = new Dictionary<string, InventoryCase>(StringComparer.Ordinal);
        var suiteFiles = new List<string>();

        foreach (var type in typeof(ConformanceHarness).Assembly.GetTypes()
                     .Where(t => t.Namespace?.StartsWith("Old8Lang.Tests.Conformance", StringComparison.Ordinal) == true)
                     .OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            foreach (var sequence in ReadCaseCollections(type))
            {
                suiteFiles.Add($"{type.FullName}.{sequence.Name}");
                foreach (var caseDef in sequence.Cases)
                {
                    if (!IsCatalogBound(caseDef, registry))
                    {
                        continue;
                    }

                    var item = new InventoryCase
                    {
                        CaseId = caseDef.CaseId,
                        Suite = type.FullName ?? type.Name,
                        FeatureIds = caseDef.FeatureIds,
                        ApiIds = caseDef.ApiIds,
                        ScenarioIds = caseDef.ResolveScenarioIds(),
                        Modes = caseDef.GetTargetModes().Select(m => m.ToString()).ToArray(),
                        AssertionIdsByMode = caseDef.GetTargetModes().ToDictionary(
                            m => m.ToString(),
                            m => AssertionPlan.ForExpectation(caseDef.GetExpectationFor(m)).ToArray()),
                        KnownDefectLink = caseDef.KnownDefectLink,
                        Policy = caseDef.Policy.ToString(),
                        EnvironmentDependencies = caseDef.EnvironmentDependencies
                    };

                    if (byCaseId.TryGetValue(item.CaseId, out var existing))
                    {
                        Assert.True(existing.ScenarioIds.SequenceEqual(item.ScenarioIds),
                            $"CaseId 重复且场景不一致: {item.CaseId}");
                        Assert.True(existing.Modes.SequenceEqual(item.Modes),
                            $"CaseId 重复且模式不一致: {item.CaseId}");
                        foreach (var modeKey in item.AssertionIdsByMode.Keys)
                        {
                            Assert.True(existing.AssertionIdsByMode.TryGetValue(modeKey, out var existingIds) &&
                                        existingIds.SequenceEqual(item.AssertionIdsByMode[modeKey]),
                                $"CaseId 重复且断言计划不一致: {item.CaseId} [{modeKey}]");
                        }

                        continue;
                    }

                    byCaseId.Add(item.CaseId, item);
                }
            }
        }

        return new ScenarioInventory
        {
            RunId = EvidenceRecorder.RunId,
            CatalogVersion = EvidenceRecorder.CatalogVersion,
            Suites = suiteFiles.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            Cases = byCaseId.Values.OrderBy(c => c.CaseId, StringComparer.Ordinal).ToArray()
        };
    }

    private static bool IsCatalogBound(ConformanceCase caseDef, CatalogRegistry registry)
    {
        if (caseDef.FeatureIds.Count == 0 && caseDef.ApiIds.Count == 0)
        {
            return false;
        }

        return caseDef.FeatureIds.All(registry.HasFeature) && caseDef.ApiIds.All(registry.HasApi);
    }

    private static IEnumerable<(string Name, IReadOnlyList<ConformanceCase> Cases)> ReadCaseCollections(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;

        foreach (var property in type.GetProperties(flags))
        {
            if (!typeof(IEnumerable<ConformanceCase>).IsAssignableFrom(property.PropertyType) ||
                property.GetIndexParameters().Length != 0)
            {
                continue;
            }

            if (property.GetValue(null) is IEnumerable<ConformanceCase> cases)
            {
                yield return (property.Name, cases.ToArray());
            }
        }

        foreach (var field in type.GetFields(flags))
        {
            if (!typeof(IEnumerable<ConformanceCase>).IsAssignableFrom(field.FieldType))
            {
                continue;
            }

            if (field.GetValue(null) is IEnumerable<ConformanceCase> cases)
            {
                yield return (field.Name, cases.ToArray());
            }
        }
    }

    private static void WriteInventory(ScenarioInventory inventory)
    {
        var configured = Environment.GetEnvironmentVariable("O8_CONFORMANCE_INVENTORY_FILE");
        var path = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(LocateRepoRoot(), "TestResults", "conformance-inventory.json")
            : Path.GetFullPath(configured.Trim());

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(inventory, JsonOptions));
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

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("无法定位 Old8Lang.Tests/Conformance/Catalog。");
    }

    private static string LocateRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Old8Lang.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return Directory.GetCurrentDirectory();
    }

    private sealed class ScenarioInventory
    {
        public required string RunId { get; init; }
        public required string CatalogVersion { get; init; }
        public required string[] Suites { get; init; }
        public required InventoryCase[] Cases { get; init; }
    }

    private sealed class InventoryCase
    {
        public required string CaseId { get; init; }
        public required string Suite { get; init; }
        public required IReadOnlyList<string> FeatureIds { get; init; }
        public required IReadOnlyList<string> ApiIds { get; init; }
        public required IReadOnlyList<string> ScenarioIds { get; init; }
        public required string[] Modes { get; init; }
        public required IReadOnlyDictionary<string, string[]> AssertionIdsByMode { get; init; }
        public string? KnownDefectLink { get; init; }
        public required string Policy { get; init; }
        public required IReadOnlyList<string> EnvironmentDependencies { get; init; }
    }
}
