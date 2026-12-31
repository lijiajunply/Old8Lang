namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

[Trait("Category", "Conformance")]
public class RequiredSyntaxBoundariesTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Error("CMD-117-ASYNC-SCOPE", "SYN-ERR-008:negative_syntax", """
            async func f() {
                async scope PrintLine("hello")
            }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),
        Contract.Error("CMD-118-EMPTY-TYPE-PARAMS", "SYN-FN-005:negative", """
            func f<>() { return 1 }
            """, code: "SYNTAX_ERROR", line: 1, stage: ExecutionStage.Parse)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void InvalidForms_AreRejectedDuringParsing(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
