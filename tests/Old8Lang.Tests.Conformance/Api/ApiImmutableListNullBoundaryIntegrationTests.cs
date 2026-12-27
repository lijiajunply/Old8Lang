namespace Old8Lang.Tests.Conformance.Api;

/// <summary>联合候选的可空注解与全 null 快照转换边界。</summary>
[Trait("Category", "Conformance")]
public class ApiImmutableListNullBoundaryIntegrationTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-INS-432-NULL-TYPED", "API-INS-432:return_value_and_type", """
            a:list<int?> <- {1, null}
            b <- a.ToImmutableList()
            c <- b.SetItem(0, null)
            PrintLine(c[0])
            PrintLine(TypeOf(c[0]).ToStr())
            PrintLine(c[1])
            PrintLine(TypeOf(c[1]).ToStr())
            PrintLine(b[0])
            PrintLine(TypeOf(b[0]).ToStr())
            """, """
            null
            Null
            null
            Null
            1
            Int
            """),
        Contract.Ok("API-INS-432-NULL-ALL", "API-INS-432:return_value_and_type", """
            a <- {null, null}.ToImmutableList()
            b <- a.SetItem(0, 7)
            PrintLine(b[0])
            PrintLine(TypeOf(b[0]).ToStr())
            PrintLine(b[1])
            PrintLine(TypeOf(b[1]).ToStr())
            c <- b.SetItem(1, 8)
            PrintLine(c)
            PrintLine(a)
            PrintLine(b)
            """, """
            7
            Int
            null
            Null
            [7, 8]
            [null, null]
            [7, null]
            """)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Api_MatchesReference(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
