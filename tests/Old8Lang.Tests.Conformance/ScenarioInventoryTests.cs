using System.Reflection;
using System.Text.Json;

namespace Old8Lang.Tests.Conformance;

/// <summary>
/// 把已编译套件中的逻辑用例落盘为本轮计划清单，供 conformance_report.py 计算覆盖；引用未登记特性时失败。
/// 仅统计引用了语法/API 清单条目的用例；P1/P4 等自造 FeatureId 的用例不进入覆盖分母。
/// </summary>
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
    public void Inventory_CoversCatalogBoundCases()
    {
        var inventory = CollectInventory();
        Assert.NotEmpty(inventory.Cases);

        var registry = CatalogRegistry.Default;
        var unknown = inventory.Cases
            .SelectMany(caseDef => caseDef.ScenarioIds.Select(scenarioId => (caseDef.CaseId, ScenarioId: scenarioId)))
            .Where(item =>
            {
                var entryId = item.ScenarioId.Split(':', 2)[0];
                return !registry.HasFeature(entryId) && !registry.HasApi(entryId);
            })
            .Select(item => $"{item.CaseId} -> {item.ScenarioId}")
            .ToArray();
        Assert.Equal(string.Empty, string.Join("\n", unknown.Take(40)));

        WriteInventory(inventory);
    }

    /// <summary>
    /// 静态规则只能看到源码中的实参；这里检查运行时的预期，防止经变量传入空错误码或空行号。
    /// 存量文件登记在 legacy-contract-debt.json，由 contract_rules.py 与 Git 历史核对。
    /// </summary>
    [Fact]
    public void LooseNegatives_AppearOnlyInRegisteredFiles()
    {
        var path = Path.Combine(LocateRepoRoot(), "tests", "Catalog", "legacy-contract-debt.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        string[] registered = [.. document.RootElement.GetProperty("looseErrors").EnumerateObject().Select(p => p.Name)];

        var unregistered =
            from type in typeof(ConformanceHarness).Assembly.GetTypes()
            where type.Namespace?.StartsWith("Old8Lang.Tests.Conformance", StringComparison.Ordinal) == true &&
                  type.Namespace != typeof(ConformanceCase).Namespace
            from sequence in ReadCaseCollections(type)
            from caseDef in sequence.Cases
            where caseDef.ModeOverrides.Values.Prepend(caseDef.CommonExpectation).Any(e =>
                e.Error is { } error && (string.IsNullOrWhiteSpace(error.ErrorCode) || error.ExpectedLine is null or < 1))
            let file = "tests/" + typeof(ConformanceHarness).Namespace +
                       type.FullName![typeof(ConformanceHarness).Namespace!.Length..].Split('+')[0].Replace('.', '/')
            where !registered.Any(key => key.StartsWith(file + ".", StringComparison.Ordinal) ||
                                         key.EndsWith("#" + caseDef.CaseId, StringComparison.Ordinal))
            select $"{file}: {caseDef.CaseId}";

        if (string.Join("\n", unregistered) is { Length: > 0 } problems)
        {
            Assert.Fail($"负例缺少错误码或行号，请改用 Contract.Error：\n{problems}");
        }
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
                        HasExplicitScenarioIds = caseDef.ScenarioIds.Count > 0,
                        Modes = [.. caseDef.GetTargetModes().Select(m => m.ToString())],
                        AssertionIdsByMode = caseDef.GetTargetModes().ToDictionary(
                            m => m.ToString(),
                            m => AssertionPlan.ForExpectation(caseDef.GetExpectationFor(m)).ToArray()),
                        KnownDefectLink = caseDef.KnownDefectLink,
                        DefectIds = [.. caseDef.DefectsByMode.Values.Concat(caseDef.AwaitingByMode.Values).Distinct().Order(StringComparer.Ordinal)],
                        OpenQuestion = caseDef.OpenQuestion,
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

        foreach (var (type, name, contracts) in ReadCliContracts())
        {
            suiteFiles.Add($"{type.FullName}.{name}");
            foreach (var contract in contracts)
            {
                Assert.True(byCaseId.TryAdd(contract.CaseId, new InventoryCase
                {
                    CaseId = contract.CaseId,
                    Suite = type.FullName ?? type.Name,
                    FeatureIds = [.. contract.EntryIds.Where(id => !id.StartsWith("API-", StringComparison.Ordinal))],
                    ApiIds = [.. contract.EntryIds.Where(id => id.StartsWith("API-", StringComparison.Ordinal))],
                    ScenarioIds = contract.ScenarioIds,
                    HasExplicitScenarioIds = true,
                    Modes = [CliContract.Mode],
                    AssertionIdsByMode = new Dictionary<string, string[]> { [CliContract.Mode] = contract.AssertionIds },
                    DefectIds = [],
                    Policy = nameof(ExecutionPolicy.FullRegression),
                    EnvironmentDependencies = []
                }), $"CaseId 重复: {contract.CaseId}");
            }
        }

        return new ScenarioInventory
        {
            RunId = EvidenceRecorder.RunId,
            CatalogVersion = EvidenceRecorder.CatalogVersion,
            Suites = [.. suiteFiles.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            Cases = [.. byCaseId.Values.OrderBy(c => c.CaseId, StringComparer.Ordinal)]
        };
    }

    private static IEnumerable<(Type Type, string Name, IReadOnlyList<CliContract> Contracts)> ReadCliContracts() =>
        from type in typeof(ConformanceHarness).Assembly.GetTypes().OrderBy(t => t.FullName, StringComparer.Ordinal)
        from property in type.GetProperties(BindingFlags.Public | BindingFlags.Static)
        where typeof(IReadOnlyList<CliContract>).IsAssignableFrom(property.PropertyType)
        select (type, property.Name, (IReadOnlyList<CliContract>)property.GetValue(null)!);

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
        var configured = System.Environment.GetEnvironmentVariable("O8_CONFORMANCE_INVENTORY_FILE");
        var path = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(LocateRepoRoot(), "TestResults", "conformance-inventory.json")
            : Path.GetFullPath(configured.Trim());

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(inventory, JsonOptions));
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

        /// <summary>场景由用例显式声明；为 false 时由 ScenarioKind 推导，只作附注。</summary>
        public required bool HasExplicitScenarioIds { get; init; }
        public required string[] Modes { get; init; }
        public required IReadOnlyDictionary<string, string[]> AssertionIdsByMode { get; init; }
        public string? KnownDefectLink { get; init; }
        /// <summary>已登记与等待登记的缺陷编号；MODE_SUPPORT 的缺陷表必须与之一致。</summary>
        public required IReadOnlyList<string> DefectIds { get; init; }
        public string? OpenQuestion { get; init; }
        public required string Policy { get; init; }
        public required IReadOnlyList<string> EnvironmentDependencies { get; init; }
    }
}
