using System.Globalization;
using System.Text;
using System.Text.Json;
using Old8Lang.Tests.Shared.IO;
using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Combinatorial.Properties;

/// <summary>
/// 固定种子有界性质测试：每个用例带独立预期或明确语义性质，失败时按坐标二分缩小并落盘复现证据。
/// 生成维度、约束、种子与缩小策略登记在 tests/Catalog/properties-plan.json。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P6Properties")]
public class PropertyBasedConformanceTests
{
    private static readonly string PlanPath =
        Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "properties-plan.json");

    private static readonly ConformanceRunner Runner = new(catalog: null);
    public static IReadOnlyList<PropertyCase> Cases { get; } = PropertyDomain.Generate(PropertyDomain.Seed);
    public static IReadOnlyList<ConformanceCase> ConformanceCases { get; } =
        Cases.Select(caseDef => caseDef.ToConformanceCase()).ToArray();

    private static readonly IReadOnlyDictionary<string, PropertyCase> CasesById =
        Cases.ToDictionary(caseDef => caseDef.CaseId, StringComparer.Ordinal);

    public static IEnumerable<object[]> CaseData() =>
        ConformanceHarness.CaseRows(Cases.Select(caseDef => caseDef.ToConformanceCase()).ToArray());

    [Fact]
    public void Plan_MatchesGeneratorDenominatorAndConstraints()
    {
        using var plan = JsonDocument.Parse(File.ReadAllText(PlanPath));
        var root = plan.RootElement;
        Assert.Equal(PropertyDomain.Seed, root.GetProperty("seed").GetInt32());
        Assert.Equal(PropertyDomain.CaseCount, root.GetProperty("caseCount").GetInt32());

        var plannedShapes = root.GetProperty("properties").EnumerateArray()
            .Select(property => property.GetProperty("shape").GetString())
            .ToArray();
        Assert.Equal(PropertyDomain.Shapes, plannedShapes);

        var constraints = root.GetProperty("constraints").EnumerateArray()
            .Select(constraint => constraint.GetString())
            .ToArray();
        Assert.Contains(constraints, constraint => constraint!.Contains('%'));

        var shrink = root.GetProperty("shrink");
        Assert.Equal("coordinate-binary-search", shrink.GetProperty("strategy").GetString());
        Assert.Contains("Artifacts/property-failures", shrink.GetProperty("evidence").GetString());

        Assert.Equal(PropertyDomain.CaseCount, Cases.Count);
        Assert.Equal(PropertyDomain.CaseCount, Cases.Select(caseDef => caseDef.CaseId).Distinct().Count());
        Assert.All(PropertyDomain.Shapes, shape => Assert.Contains(Cases, caseDef => caseDef.Shape == shape));
    }

    [Fact]
    public void Generation_IsDeterministicAndSatisfiesPrerequisites()
    {
        var first = PropertyDomain.Generate(PropertyDomain.Seed);
        var second = PropertyDomain.Generate(PropertyDomain.Seed);
        Assert.Equal(first, second);

        Assert.All(first, caseDef =>
        {
            Assert.InRange(caseDef.Left, -500, 500);
            Assert.InRange(caseDef.Right, -500, 500);
            if (caseDef.Operator == "%")
            {
                Assert.True(caseDef.Left >= 0 && caseDef.Right > 0,
                    $"% 前提被破坏: {caseDef.CaseId} ({caseDef.Left} % {caseDef.Right})");
            }
            if (caseDef.Shape == PropertyDomain.StringShape)
            {
                Assert.InRange(caseDef.Left, 0, 20);
                Assert.InRange(caseDef.Right, 0, 20);
            }
            Assert.EndsWith("\n", caseDef.ExpectedStdout, StringComparison.Ordinal);
        });
    }

    [Theory]
    [MemberData(nameof(CaseData))]
    public void PropertyCase_PassesThreeModesWithIndependentExpectation(string caseId, ConformanceCase caseDef)
    {
        Assert.True(CasesById.ContainsKey(caseId), $"未登记的生成用例: {caseId}");
        try
        {
            ConformanceHarness.Verify(caseDef, Runner);
        }
        catch (Xunit.Sdk.XunitException ex)
        {
            var artifactPath = PropertyFailureArtifacts.Capture(CasesById[caseId], Runner, ex.Message);
            throw new Xunit.Sdk.XunitException($"{ex.Message}\n最小化复现已保存: {artifactPath}");
        }
    }

    [Fact]
    public void Shrink_SyntheticCounterexampleReachesCoordinateMinimum()
    {
        var origin = new PropertyCase(0, PropertyDomain.ArithmeticShape, "+", 400, 350,
            "a <- 400\nb <- 350\nPrintLine(a + b)\n", "750\n");
        static bool Fails(PropertyCase candidate) => candidate.Left + candidate.Right > 100;

        var minimal = PropertyShrinker.Minimize(origin, Fails);
        Assert.True(Fails(minimal));
        Assert.True(minimal.Left + minimal.Right <= 101,
            $"未缩小到边界: {minimal.Left} + {minimal.Right}");
        foreach (var candidate in PropertyShrinker.OneStepCandidates(minimal))
        {
            Assert.False(Fails(candidate),
                $"还能继续缩小: {minimal.Left}+{minimal.Right} -> {candidate.Left}+{candidate.Right}");
        }
    }

    [Fact]
    public void Shrink_RealRunnerFailureProducesReplayableArtifact()
    {
        var origin = PropertyDomain.Generate(PropertyDomain.Seed)
            .First(caseDef => caseDef.Shape == PropertyDomain.ArithmeticShape && caseDef.Operator == "+");
        static ConformanceCase Sabotaged(PropertyCase candidate) => candidate.ToConformanceCase() with
        {
            CommonExpectation = ModeExpectation.Success(stdout: "definitely-not-the-sum\n")
        };
        var predicate = (PropertyCase candidate) => !Runner.Run(Sabotaged(candidate)).RawPassed;
        Assert.True(predicate(origin));

        var minimal = PropertyShrinker.Minimize(origin, predicate);
        Assert.True(predicate(minimal));

        var path = PropertyFailureArtifacts.Write(origin, minimal, Sabotaged(minimal), Runner,
            "独立预期被故意篡改，用于验证缩小与复现证据，不是产品缺陷。");
        Assert.True(File.Exists(path));
        Assert.True(File.Exists(Path.ChangeExtension(path, ".old8")));
        var text = File.ReadAllText(path);
        Assert.Contains("coordinate-binary-search", text, StringComparison.Ordinal);
        Assert.Contains("原始用例", text, StringComparison.Ordinal);
        Assert.Contains("最小化用例", text, StringComparison.Ordinal);
    }
}

public sealed record PropertyCase(
    int Index,
    string Shape,
    string Operator,
    long Left,
    long Right,
    string Source,
    string ExpectedStdout)
{
    public string CaseId => $"PROP-{Index + 1:D4}";

    public ConformanceCase ToConformanceCase() => new()
    {
        CaseId = CaseId,
        FeatureIds = ["SYN-OP-001"],
        ScenarioKind = ScenarioKind.Normal,
        SourceCode = Source,
        CommonExpectation = ModeExpectation.Success(stdout: ExpectedStdout),
        Seed = PropertyDomain.Seed,
        Policy = ExecutionPolicy.FullRegression
    };
}

internal sealed class DeterministicRandom(ulong seed)
{
    private ulong _state = seed;

    public long Next(long minInclusive, long maxExclusive)
    {
        _state = unchecked(_state * 6364136223846793005UL + 1442695040888963407UL);
        var value = (long)(_state >> 33);
        var range = maxExclusive - minInclusive;
        return minInclusive + value % range;
    }
}

internal static class PropertyDomain
{
    public const int Seed = 20261212;
    public const int CaseCount = 48;
    public const string ArithmeticShape = "binary-arith";
    public const string ComparisonShape = "comparison-chain";
    public const string StringShape = "string-concat-length";
    public static readonly string[] Shapes = [ArithmeticShape, ComparisonShape, StringShape];
    public static readonly string[] ArithmeticOperators = ["+", "-", "*", "%"];
    public static readonly string[] ComparisonOperators = ["<", "<=", ">", ">=", "==", "!="];

    public static IReadOnlyList<PropertyCase> Generate(int seed)
    {
        var random = new DeterministicRandom((ulong)seed);
        var cases = new List<PropertyCase>(CaseCount);
        for (var index = 0; index < CaseCount; index++)
        {
            var shape = Shapes[index % Shapes.Length];
            cases.Add(shape switch
            {
                ArithmeticShape => GenerateArithmetic(index, random),
                ComparisonShape => GenerateComparison(index, random),
                _ => GenerateString(index, random)
            });
        }
        return cases;
    }

    public static PropertyCase Rebuild(PropertyCase template, long left, long right)
    {
        if (template.Operator == "%" && (left < 0 || right <= 0))
            throw new ArgumentOutOfRangeException(nameof(left), "缩小候选违反 % 前提。");
        if (template.Shape == StringShape && (left < 0 || right < 0 || left > 20 || right > 20))
            throw new ArgumentOutOfRangeException(nameof(left), "字符串长度候选越界。");

        return template.Shape switch
        {
            ArithmeticShape => new PropertyCase(template.Index, template.Shape, template.Operator, left, right,
                $"a <- {left}\nb <- {right}\nPrintLine(a {template.Operator} b)\n",
                FormatInteger(EvaluateArithmetic(template.Operator, left, right))),
            ComparisonShape => new PropertyCase(template.Index, template.Shape, template.Operator, left, right,
                $"a <- {left}\nb <- {right}\nr <- 0\nif a {template.Operator} b {{\n    r <- 1\n}}\nPrintLine(r)\n",
                EvaluateComparison(template.Operator, left, right) ? "1\n" : "0\n"),
            _ => new PropertyCase(template.Index, template.Shape, template.Operator, left, right,
                $"s <- \"{new string('a', (int)left)}\" + \"{new string('b', (int)right)}\"\nPrintLine(s.Length())\n",
                FormatInteger(left + right))
        };
    }

    public static long EvaluateArithmetic(string op, long left, long right) => op switch
    {
        "+" => left + right,
        "-" => left - right,
        "*" => left * right,
        "%" => left % right,
        _ => throw new ArgumentOutOfRangeException(nameof(op), op, "未知算术运算符")
    };

    public static bool EvaluateComparison(string op, long left, long right) => op switch
    {
        "<" => left < right,
        "<=" => left <= right,
        ">" => left > right,
        ">=" => left >= right,
        "==" => left == right,
        "!=" => left != right,
        _ => throw new ArgumentOutOfRangeException(nameof(op), op, "未知比较运算符")
    };

    private static PropertyCase GenerateArithmetic(int index, DeterministicRandom random)
    {
        var op = ArithmeticOperators[random.Next(0, ArithmeticOperators.Length)];
        var left = random.Next(-500, 501);
        var right = random.Next(-500, 501);
        if (op == "%")
        {
            left = Math.Abs(left);
            right = Math.Abs(right);
            if (right == 0) right = 1;
        }

        var expected = EvaluateArithmetic(op, left, right);
        return new PropertyCase(index, ArithmeticShape, op, left, right,
            $"a <- {left}\nb <- {right}\nPrintLine(a {op} b)\n", FormatInteger(expected));
    }

    private static PropertyCase GenerateComparison(int index, DeterministicRandom random)
    {
        var op = ComparisonOperators[random.Next(0, ComparisonOperators.Length)];
        var left = random.Next(-500, 501);
        var right = random.Next(-500, 501);
        var expected = EvaluateComparison(op, left, right);
        return new PropertyCase(index, ComparisonShape, op, left, right,
            $"a <- {left}\nb <- {right}\nr <- 0\nif a {op} b {{\n    r <- 1\n}}\nPrintLine(r)\n",
            expected ? "1\n" : "0\n");
    }

    private static PropertyCase GenerateString(int index, DeterministicRandom random)
    {
        var left = random.Next(0, 21);
        var right = random.Next(0, 21);
        return new PropertyCase(index, StringShape, "concat", left, right,
            $"s <- \"{new string('a', (int)left)}\" + \"{new string('b', (int)right)}\"\nPrintLine(s.Length())\n",
            FormatInteger(left + right));
    }

    private static string FormatInteger(long value) => value.ToString(CultureInfo.InvariantCulture) + "\n";
}

internal static class PropertyShrinker
{
    private const int MaxRoundsPerCoordinate = 32;

    /// <summary>
    /// 逐坐标二分缩小：假设反例在操作数向 0 靠近时单调（本套性质均满足），
    /// 若实际不单调，仍能返回一个更小的反例但不再保证全局最小。
    /// </summary>
    public static PropertyCase Minimize(PropertyCase original, Func<PropertyCase, bool> fails)
    {
        if (!fails(original)) throw new InvalidOperationException("原始用例不满足失败谓词，无法缩小。");

        var current = original;
        foreach (var coordinate in new[] { 0, 1 })
        {
            var high = coordinate == 0 ? current.Left : current.Right;
            var low = 0L;
            for (var round = 0; round < MaxRoundsPerCoordinate && high - low > 1; round++)
            {
                var middle = low + (high - low) / 2;
                if (!TryRebuild(current, coordinate, middle, out var candidate))
                {
                    low = middle;
                    continue;
                }
                if (fails(candidate))
                {
                    high = middle;
                    current = candidate;
                }
                else
                {
                    low = middle;
                }
            }

            if (low != high && TryRebuild(current, coordinate, high, out var shrunk))
                current = shrunk;
        }
        return current;
    }

    public static IEnumerable<PropertyCase> OneStepCandidates(PropertyCase current)
    {
        if (current.Left > 0 && TryRebuild(current, 0, current.Left - 1, out var left))
            yield return left;
        if (current.Right > 0 && TryRebuild(current, 1, current.Right - 1, out var right))
            yield return right;
    }

    private static bool TryRebuild(PropertyCase current, int coordinate, long value, out PropertyCase rebuilt)
    {
        try
        {
            rebuilt = coordinate == 0
                ? PropertyDomain.Rebuild(current, value, current.Right)
                : PropertyDomain.Rebuild(current, current.Left, value);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            rebuilt = current;
            return false;
        }
    }
}

internal static class PropertyFailureArtifacts
{
    public static string Capture(PropertyCase original, ConformanceRunner runner, string failureMessage)
    {
        var predicate = (PropertyCase candidate) => !runner.Run(candidate.ToConformanceCase()).RawPassed;
        var minimal = PropertyShrinker.Minimize(original, predicate);
        return Write(original, minimal, minimal.ToConformanceCase(), runner, failureMessage);
    }

    public static string Write(
        PropertyCase original,
        PropertyCase minimal,
        ConformanceCase minimalReporter,
        ConformanceRunner runner,
        string failureMessage)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Artifacts", "property-failures");
        Directory.CreateDirectory(directory);

        var reportPath = Path.Combine(directory, original.CaseId + ".md");
        var sourcePath = Path.ChangeExtension(reportPath, ".old8");
        File.WriteAllText(sourcePath, minimal.Source);

        var text = new StringBuilder()
            .AppendLine("# 性质测试失败复现")
            .AppendLine()
            .AppendLine($"- seed={PropertyDomain.Seed}")
            .AppendLine($"- 用例: {original.CaseId} / {original.Shape} / {original.Operator}")
            .AppendLine($"- 维度: arithmetic{{{string.Join(",", PropertyDomain.ArithmeticOperators)}}} × comparison{{{string.Join(",", PropertyDomain.ComparisonOperators)}}} × string-length[0,20]")
            .AppendLine("- 缩小策略: coordinate-binary-search")
            .AppendLine()
            .AppendLine("## 原始用例")
            .AppendLine()
            .AppendLine($"- 参数: left={original.Left}, right={original.Right}")
            .AppendLine($"- 预期输出: {Escape(original.ExpectedStdout)}")
            .AppendLine("```old8")
            .AppendLine(original.Source.TrimEnd())
            .AppendLine("```")
            .AppendLine()
            .AppendLine("## 最小化用例")
            .AppendLine()
            .AppendLine($"- 参数: left={minimal.Left}, right={minimal.Right}")
            .AppendLine($"- 预期输出: {Escape(minimal.ExpectedStdout)}")
            .AppendLine("```old8")
            .AppendLine(minimal.Source.TrimEnd())
            .AppendLine("```")
            .AppendLine()
            .AppendLine("## 失败原因")
            .AppendLine()
            .AppendLine(failureMessage)
            .AppendLine()
            .AppendLine("## 最小化三模式结果")
            .AppendLine()
            .AppendLine(runner.Run(minimalReporter).FormatDiagnosticReport())
            .ToString();

        File.WriteAllText(reportPath, text);
        return reportPath;
    }

    private static string Escape(string value) =>
        value.Replace("\n", "\\n", StringComparison.Ordinal);
}
