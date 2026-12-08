using System.Globalization;
using System.Text;
using System.Text.Json;
using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Combinatorial;

/// <summary>
/// 受限成对组合：receiver（list/array）× element（int/string）× size（0/1/4）。
/// 固定种子生成，覆盖全部维度对；failure 输出保存 seed、维度元组、最小化源码与三模式结果。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P4Combinatorial")]
public class PairwiseGenerationTests
{
    private const int Seed = 20261208;
    private static readonly string PlanPath =
        Path.Combine(AppContext.BaseDirectory, "Conformance", "Combinatorial", "pairwise-plan.json");
    private static readonly PairwisePlanDocument Plan = PairwisePlanDocument.Load(PlanPath);
    private static readonly ConformanceRunner Runner = new(catalog: null);

    private static readonly IReadOnlyList<PairwiseTuple> Tuples = ConstrainedPairwise.Generate(Seed);
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
        Tuples.Select((tuple, index) => PairwiseCaseFactory.Build(tuple, index, Seed)).ToArray();

    private static readonly IReadOnlyDictionary<string, PairwiseTuple> TuplesByCaseId =
        Cases.Select((caseDef, index) => (caseDef.CaseId, Tuples[index]))
            .ToDictionary(pair => pair.CaseId, pair => pair.Item2, StringComparer.Ordinal);

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Fact]
    public void Plan_MatchesGeneratorAndCoverageDenominator()
    {
        Assert.Equal(Seed, Plan.Seed);
        Assert.Empty(Plan.IllegalCombinations);
        Assert.Equal(PairwiseDomain.Receivers, Plan.Dimensions.Single(d => d.Name == "receiver").Values);
        Assert.Equal(PairwiseDomain.Elements, Plan.Dimensions.Single(d => d.Name == "element").Values);
        Assert.Equal(PairwiseDomain.Sizes.Select(s => s.ToString(CultureInfo.InvariantCulture)),
            Plan.Dimensions.Single(d => d.Name == "size").Values);

        Assert.Equal(PairwiseDomain.FullCombinationCount, Plan.FullCombinationCount);
        Assert.Equal(PairwiseDomain.EnumeratePairs().Count, Plan.PairCount);
        Assert.Equal(Plan.GeneratedCaseCount, Tuples.Count);
        Assert.Equal(Plan.PairCount, ConstrainedPairwise.CoveredPairCount(Tuples));
    }

    [Fact]
    public void Generation_IsDeterministicForFixedSeed()
    {
        var first = ConstrainedPairwise.Generate(Seed);
        var second = ConstrainedPairwise.Generate(Seed);
        Assert.Equal(first, second);
        Assert.All(first, tuple => Assert.Contains(tuple, PairwiseDomain.EnumerateAll()));
    }

    [Theory]
    [MemberData(nameof(CaseData))]
    public void PairwiseTuples_PassThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        try
        {
            ConformanceHarness.Verify(caseDef, Runner);
        }
        catch (Xunit.Sdk.XunitException ex)
        {
            var tuple = TuplesByCaseId[caseId];
            var index = Cases.ToList().FindIndex(c => c.CaseId == caseId);
            var artifactPath = PairwiseFailureArtifacts.Capture(tuple, index, Seed, Runner, ex.Message);
            throw new Xunit.Sdk.XunitException($"{ex.Message}\n最小化复现已保存: {artifactPath}");
        }
    }

    [Fact]
    public void FailureArtifacts_SaveMinimizedSourceSeedTupleAndThreeModes()
    {
        var failing = new ConformanceCase
        {
            CaseId = "P4-PW-SELFTEST",
            FeatureIds = ["P4-PAIRWISE-SELFTEST"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = "PrintLine(\"actual\")\n",
            CommonExpectation = ModeExpectation.Success(stdout: "expected\n")
        };

        var report = Runner.Run(failing);
        Assert.False(report.RawPassed);
        var path = PairwiseFailureArtifacts.Write(failing, new PairwiseTuple("list", "int", 1), Seed, report, "self-test");
        try
        {
            var text = File.ReadAllText(path);
            Assert.Contains($"seed={Seed}", text, StringComparison.Ordinal);
            Assert.Contains("receiver=list", text, StringComparison.Ordinal);
            Assert.Contains("Mode: Interpreter", text, StringComparison.Ordinal);
            Assert.Contains("Mode: Il", text, StringComparison.Ordinal);
            Assert.Contains("Mode: Vm", text, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.ChangeExtension(path, ".old8")));
        }
        finally
        {
            File.Delete(path);
            var sourcePath = Path.ChangeExtension(path, ".old8");
            if (File.Exists(sourcePath))
            {
                File.Delete(sourcePath);
            }
        }
    }
}

internal sealed record PairwiseTuple(string Receiver, string Element, int Size);

internal static class PairwiseDomain
{
    public static readonly IReadOnlyList<string> Receivers = ["list", "array"];
    public static readonly IReadOnlyList<string> Elements = ["int", "string"];
    public static readonly IReadOnlyList<int> Sizes = [0, 1, 4];

    public static int FullCombinationCount => Receivers.Count * Elements.Count * Sizes.Count;

    public static IReadOnlyList<PairwiseTuple> EnumerateAll()
    {
        List<PairwiseTuple> tuples = [];
        foreach (var receiver in Receivers)
        foreach (var element in Elements)
        foreach (var size in Sizes)
        {
            tuples.Add(new PairwiseTuple(receiver, element, size));
        }

        return tuples;
    }

    public static IReadOnlyList<string> Literals(PairwiseTuple tuple)
    {
        var pool = tuple.Element == "int"
            ? new[] { "1", "2", "3", "4" }
            : new[] { "\"a\"", "\"bb\"", "\"c\"", "\"dd\"" };
        return pool.Take(tuple.Size).ToArray();
    }

    public static string ExpectedStdout(PairwiseTuple tuple)
    {
        List<string> values = [];
        foreach (var literal in Literals(tuple))
        {
            if (tuple.Element == "int")
            {
                var doubled = int.Parse(literal, CultureInfo.InvariantCulture) * 2;
                if (doubled > 2)
                {
                    values.Add(doubled.ToString(CultureInfo.InvariantCulture));
                }
            }
            else
            {
                var mapped = literal.Trim('"') + "!";
                if (mapped.Length > 2)
                {
                    values.Add(mapped);
                }
            }
        }

        return $"count={values.Count}\nvalues=[{string.Join(",", values)}]\n";
    }

    public static IReadOnlySet<string> EnumeratePairs()
    {
        HashSet<string> pairs = new(StringComparer.Ordinal);
        foreach (var tuple in EnumerateAll())
        {
            foreach (var pair in PairsOf(tuple))
            {
                pairs.Add(pair);
            }
        }

        return pairs;
    }

    public static IEnumerable<string> PairsOf(PairwiseTuple tuple)
    {
        yield return Pair("receiver", tuple.Receiver, "element", tuple.Element);
        yield return Pair("receiver", tuple.Receiver, "size", tuple.Size.ToString(CultureInfo.InvariantCulture));
        yield return Pair("element", tuple.Element, "size", tuple.Size.ToString(CultureInfo.InvariantCulture));
    }

    private static string Pair(string leftName, string leftValue, string rightName, string rightValue) =>
        $"{leftName}={leftValue}|{rightName}={rightValue}";
}

internal static class ConstrainedPairwise
{
    /// <summary>
    /// 固定种子的贪心两两覆盖：每轮选覆盖未覆盖维度对最多的元组，同分取洗牌后的先后顺序。
    /// 使用自带 LCG 而非 System.Random，保证跨运行时版本可复现。
    /// </summary>
    public static IReadOnlyList<PairwiseTuple> Generate(int seed)
    {
        var shuffled = Shuffle(PairwiseDomain.EnumerateAll(), seed);
        var uncovered = new HashSet<string>(PairwiseDomain.EnumeratePairs(), StringComparer.Ordinal);
        List<PairwiseTuple> selected = [];

        while (uncovered.Count > 0)
        {
            PairwiseTuple? best = null;
            var bestGain = -1;
            foreach (var tuple in shuffled)
            {
                if (selected.Contains(tuple))
                {
                    continue;
                }

                var gain = PairwiseDomain.PairsOf(tuple).Count(uncovered.Contains);
                if (gain > bestGain)
                {
                    best = tuple;
                    bestGain = gain;
                }
            }

            if (best is null || bestGain <= 0)
            {
                throw new InvalidOperationException("约束成对组合生成失败：没有元组能覆盖剩余维度对。");
            }

            selected.Add(best);
            foreach (var pair in PairwiseDomain.PairsOf(best))
            {
                uncovered.Remove(pair);
            }
        }

        return selected;
    }

    public static int CoveredPairCount(IReadOnlyList<PairwiseTuple> tuples) =>
        tuples.SelectMany(PairwiseDomain.PairsOf).ToHashSet(StringComparer.Ordinal).Count;

    private static IReadOnlyList<PairwiseTuple> Shuffle(IReadOnlyList<PairwiseTuple> tuples, int seed)
    {
        var list = tuples.ToList();
        var random = new DeterministicRandom(seed);
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }

    private sealed class DeterministicRandom(int seed)
    {
        private uint _state = unchecked((uint)seed);

        public int Next(int maxExclusive)
        {
            _state = unchecked(_state * 1664525u + 1013904223u);
            return (int)(_state % (uint)maxExclusive);
        }
    }
}

internal static class PairwiseCaseFactory
{
    public static ConformanceCase Build(PairwiseTuple tuple, int index, int seed)
    {
        var literals = PairwiseDomain.Literals(tuple);
        var literal = tuple.Receiver == "list"
            ? "{" + string.Join(", ", literals) + "}"
            : "[" + string.Join(", ", literals) + "]";
        var mapExpr = tuple.Element == "int" ? "x * 2" : "x + \"!\"";
        var filterExpr = tuple.Element == "int" ? "x > 2" : "x.Length > 2";
        var source = "vals <- " + literal + "\n"
                     + "result <- vals.Map((x) -> " + mapExpr + ").Filter((x) -> " + filterExpr + ")\n"
                     + "PrintLine(\"count=\" + result.Count().ToStr())\n"
                     + "PrintLine(\"values=[\" + result.Join(\",\") + \"]\")\n";

        return new ConformanceCase
        {
            CaseId = $"P4-PW-{index:00}-{tuple.Receiver}-{tuple.Element}-{tuple.Size}",
            FeatureIds = ["P4-PAIRWISE"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = source,
            Seed = seed,
            CommonExpectation = ModeExpectation.Success(stdout: PairwiseDomain.ExpectedStdout(tuple))
        };
    }
}

internal static class PairwiseFailureArtifacts
{
    public static string Capture(
        PairwiseTuple tuple,
        int index,
        int seed,
        ConformanceRunner runner,
        string failureMessage)
    {
        var originalCase = PairwiseCaseFactory.Build(tuple, index, seed);
        var originalReport = runner.Run(originalCase);

        var minimizedTuple = tuple;
        var minimizedCase = originalCase;
        var minimizedReport = originalReport;
        foreach (var size in PairwiseDomain.Sizes.Where(size => size < tuple.Size).OrderByDescending(size => size))
        {
            var candidateTuple = tuple with { Size = size };
            var candidate = PairwiseCaseFactory.Build(candidateTuple, index, seed);
            var report = runner.Run(candidate);
            if (!report.RawPassed)
            {
                minimizedTuple = candidateTuple;
                minimizedCase = candidate;
                minimizedReport = report;
            }
        }

        var text = new StringBuilder()
            .AppendLine("# Pairwise 失败复现")
            .AppendLine()
            .AppendLine($"- seed={seed}")
            .AppendLine($"- 原始元组: receiver={tuple.Receiver}, element={tuple.Element}, size={tuple.Size}")
            .AppendLine($"- 维度: receiver{{{string.Join(",", PairwiseDomain.Receivers)}}} × element{{{string.Join(",", PairwiseDomain.Elements)}}} × size{{{string.Join(",", PairwiseDomain.Sizes)}}}")
            .AppendLine("- 非法组合约束: 无（12 个组合全部合法）")
            .AppendLine($"- 最小化元组: receiver={minimizedTuple.Receiver}, element={minimizedTuple.Element}, size={minimizedTuple.Size}")
            .AppendLine()
            .AppendLine("## 失败原因")
            .AppendLine()
            .AppendLine(failureMessage)
            .AppendLine()
            .AppendLine("## 原始三模式结果")
            .AppendLine()
            .AppendLine(originalReport.FormatDiagnosticReport())
            .AppendLine("## 最小化源码")
            .AppendLine()
            .AppendLine("```old8")
            .AppendLine(minimizedCase.SourceCode.TrimEnd())
            .AppendLine("```")
            .AppendLine()
            .AppendLine("## 最小化三模式结果")
            .AppendLine()
            .AppendLine(minimizedReport.FormatDiagnosticReport())
            .ToString();

        return Write(originalCase, tuple, seed, originalReport, failureMessage, text);
    }

    public static string Write(
        ConformanceCase caseDef,
        PairwiseTuple tuple,
        int seed,
        ConformanceReport report,
        string failureMessage,
        string? summaryText = null)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Artifacts", "pairwise-failures");
        Directory.CreateDirectory(directory);

        var sourcePath = Path.Combine(directory, caseDef.CaseId + ".old8");
        var reportPath = Path.Combine(directory, caseDef.CaseId + ".md");
        File.WriteAllText(sourcePath, caseDef.SourceCode);

        var text = summaryText ?? new StringBuilder()
            .AppendLine("# Pairwise 失败复现")
            .AppendLine()
            .AppendLine($"- seed={seed}")
            .AppendLine($"- 元组: receiver={tuple.Receiver}, element={tuple.Element}, size={tuple.Size}")
            .AppendLine($"- 维度: receiver{{{string.Join(",", PairwiseDomain.Receivers)}}} × element{{{string.Join(",", PairwiseDomain.Elements)}}} × size{{{string.Join(",", PairwiseDomain.Sizes)}}}")
            .AppendLine("- 非法组合约束: 无（12 个组合全部合法）")
            .AppendLine()
            .AppendLine("## 失败原因")
            .AppendLine()
            .AppendLine(failureMessage)
            .AppendLine()
            .AppendLine("## 三模式结果")
            .AppendLine()
            .AppendLine(report.FormatDiagnosticReport())
            .ToString();

        File.WriteAllText(reportPath, text);
        return reportPath;
    }
}

internal sealed class PairwisePlanDocument
{
    public int Seed { get; set; }
    public List<PairwisePlanDimension> Dimensions { get; set; } = [];
    public List<string> IllegalCombinations { get; set; } = [];
    public string ExclusionNotes { get; set; } = "";
    public int FullCombinationCount { get; set; }
    public int PairCount { get; set; }
    public int GeneratedCaseCount { get; set; }

    public static PairwisePlanDocument Load(string path)
    {
        var document = JsonSerializer.Deserialize<PairwisePlanDocument>(
            File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip });
        return document ?? throw new InvalidOperationException($"无法解析 pairwise 清单: {path}");
    }
}

internal sealed class PairwisePlanDimension
{
    public string Name { get; set; } = "";
    public List<string> Values { get; set; } = [];
}
