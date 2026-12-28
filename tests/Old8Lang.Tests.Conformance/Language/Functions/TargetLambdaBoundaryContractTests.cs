namespace Old8Lang.Tests.Conformance.Language.Functions;

/// <summary>S0 成功契约；错误动态行为继续由 CMD-001/002/037 原账本裁定。</summary>
[Trait("Category", "Conformance")]
public class TargetLambdaBoundaryContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-FN-009-S0-LOCAL-OMITTED", "SYN-FN-009:normal", """
            func sample():int {
                square:(int) -> int <- (x) -> x * x
                return square(4)
            }
            PrintLine(sample())
            """, "16").Staged(),
        Contract.Ok("SYN-FN-009-S0-LOCAL-EXPLICIT", "SYN-FN-009:normal", """
            func sample():int {
                square:(int) -> int <- (x:int) -> x * x
                return square(4)
            }
            PrintLine(sample())
            """, "16").Staged()
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void TargetLambda_PassesStages(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
