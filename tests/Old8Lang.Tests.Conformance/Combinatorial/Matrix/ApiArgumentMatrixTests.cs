namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>API × 非法实参矩阵。默认档每个 API 抽取一种，其余由 extended 档运行。</summary>
[Trait("Category", "Conformance")]
public class ApiArgumentMatrixTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } = [.. ApiArgumentMatrix.All.Where(ApiArgumentMatrix.IsInDefaultTier)];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    // 用方法而不是属性提供：清单只统计默认档的计划。
    public static IEnumerable<object[]> NightlyCaseData() =>
        ConformanceHarness.CaseRows([.. ApiArgumentMatrix.All.Where(c => !ApiArgumentMatrix.IsInDefaultTier(c))]);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void InvalidArguments_RaiseCatchableLanguageError(string caseId, ConformanceCase caseDef) => Verify(caseId, caseDef);

    [Theory]
    [Trait("Category", "Nightly")]
    [MemberData(nameof(NightlyCaseData))]
    public void RemainingInvalidArguments_RaiseCatchableLanguageError(string caseId, ConformanceCase caseDef) => Verify(caseId, caseDef);

    private static void Verify(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
