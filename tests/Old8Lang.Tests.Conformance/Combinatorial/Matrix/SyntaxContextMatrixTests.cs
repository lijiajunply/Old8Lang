namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>
/// 语法 × 语境矩阵。默认档运行固定抽样、已登记缺陷和 <c>O8_MATRIX_FEATURES</c> 指定的特性；
/// 其余组合标为 Nightly，由 extended 档运行。
/// </summary>
[Trait("Category", "Conformance")]
public class SyntaxContextMatrixTests
{
    private static readonly HashSet<string> ChangedFeatures =
        [.. (System.Environment.GetEnvironmentVariable("O8_MATRIX_FEATURES") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
        [.. SyntaxContextMatrix.All.Where(c => SyntaxContextMatrix.IsInDefaultTier(c, ChangedFeatures))];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    // 用方法而不是属性提供：清单只统计默认档的计划。
    public static IEnumerable<object[]> NightlyCaseData() => ConformanceHarness.CaseRows(
        [.. SyntaxContextMatrix.All.Where(c => !SyntaxContextMatrix.IsInDefaultTier(c, ChangedFeatures))]);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Snippet_BehavesTheSameInEveryContext(string caseId, ConformanceCase caseDef) => Verify(caseId, caseDef);

    [Theory]
    [Trait("Category", "Nightly")]
    [MemberData(nameof(NightlyCaseData))]
    public void Snippet_BehavesTheSameInRemainingContexts(string caseId, ConformanceCase caseDef) => Verify(caseId, caseDef);

    private static void Verify(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
