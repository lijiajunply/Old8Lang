namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

[Trait("Category", "Conformance")]
public class IntegerPowerOverflowTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("CMD-026-POW-BOUNDARIES", "SYN-OP-001:int32_overflow_diff", """
            PrintLine((-2) ^ 31)
            PrintLine(2 ^ 30)
            PrintLine(0 ^ 0)
            PrintLine((-1) ^ 2147483647)
            """, "-2147483648\n1073741824\n1\n-1"),
        Contract.Error("CMD-026-POW-POSITIVE-OVERFLOW", "SYN-OP-001:int32_overflow_diff", """
            PrintLine(2 ^ 31)
            """, code: "OVERFLOW_ERROR", line: 1),
        Contract.Error("CMD-026-POW-NEGATIVE-OVERFLOW", "SYN-OP-001:int32_overflow_diff", """
            PrintLine((-2) ^ 32)
            """, code: "OVERFLOW_ERROR", line: 1),
        Contract.Ok("CMD-026-SUM-MIXED", "API-INS-053:boundary", """
            PrintLine({2147483647, 1, 0.5}.Sum())
            PrintLine({-2147483648, -1, 0.5}.Sum())
            """, "2147483648.5\n-2147483648.5"),
        Contract.Error("CMD-026-SUM-NEGATIVE-OVERFLOW", "API-INS-053:boundary", """
            a <- {-2147483647, -2}
            PrintLine(a.Sum())
            """, code: "OVERFLOW_ERROR", line: 2)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void IntegerPower_UsesCheckedInt32Semantics(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
