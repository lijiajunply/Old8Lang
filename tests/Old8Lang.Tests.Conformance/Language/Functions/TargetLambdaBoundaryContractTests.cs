namespace Old8Lang.Tests.Conformance.Language.Functions;

/// <summary>S0 目标函数类型 Lambda 契约（含显式/省略形参与动态错误边界）；其余既有缺陷由 CMD-001/002/037 原账本裁定。</summary>
[Trait("Category", "Conformance")]
public class TargetLambdaBoundaryContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-FN-009-S0-FILE-OMITTED", "SYN-FN-009:normal", """
            square:(int) -> int <- (x) -> x * x
            PrintLine(square(4))
            """, "16"),
        Contract.Ok("SYN-FN-009-S0-FILE-EXPLICIT", "SYN-FN-009:normal", """
            square:(int) -> int <- (x:int) -> x * x
            PrintLine(square(4))
            """, "16"),
        Contract.Ok("SYN-FN-009-S0-LOCAL-OMITTED", "SYN-FN-009:normal", """
            func sample():int {
                square:(int) -> int <- (x) -> x * x
                return square(4)
            }
            PrintLine(sample())
            """, "16"),
        Contract.Ok("SYN-FN-009-S0-LOCAL-EXPLICIT", "SYN-FN-009:normal", """
            func sample():int {
                square:(int) -> int <- (x:int) -> x * x
                return square(4)
            }
            PrintLine(sample())
            """, "16"),
        Contract.Ok("SYN-FN-009-S0-WRONG-ARG", "SYN-FN-009:callback_validation", """
            square:(int) -> int <- (x) -> x * x
            try { PrintLine(square("bad")) } catch e { PrintLine(e.ErrorCode) }
            """, "TYPE_ERROR"),
        Contract.Ok("SYN-FN-009-S0-WRONG-RETURN", "SYN-FN-009:callback_validation", """
            square:(int) -> int <- (x) -> "bad"
            try { PrintLine(square(4)) } catch e { PrintLine(e.ErrorCode) }
            """, "TYPE_ERROR")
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
