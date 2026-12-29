namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Net 模块类成员（API-MOD-229 等）。<c>HttpWebClient.ToString</c> 继承自 <c>object</c>，
/// 三类执行模式都可调用并返回类型全名；此套件不访问网络。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiNetModuleConformanceTests
{
    private const string ClientTypeName = "Old8Lang.NetLib.HttpWebClient";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-MOD-229-N1", "API-MOD-229:normal", """
            import Net
            c <- Net.HttpWebClient()
            s <- c.ToString()
            PrintLine(s)
            PrintLine(Type(s).ToStr())
            """, $"""
            {ClientTypeName}
            String
            """),

        Contract.Ok("API-MOD-229-I1", "API-MOD-229:import_alias_and_selective", """
            import Net as N
            import { HttpWebClient } from Net
            a <- N.HttpWebClient().ToString()
            b <- HttpWebClient().ToString()
            PrintLine(a == b)
            PrintLine(a)
            """, $"""
            true
            {ClientTypeName}
            """),

        Contract.Ok("API-MOD-229-B1", "API-MOD-229:boundary", """
            import Net
            c1 <- Net.HttpWebClient()
            c2 <- Net.HttpWebClient()
            s1 <- c1.ToString()
            s2 <- c2.ToString()
            PrintLine(s1 == s2)
            PrintLine(s1.Length() > 0)
            PrintLine(s1)
            """, $"""
            true
            true
            {ClientTypeName}
            """),

        Contract.Ok("API-MOD-229-E1", "API-MOD-229:invalid_args_negative", """
            import Net
            c <- Net.HttpWebClient()
            try {
                c.ToString(1)
                PrintLine("accepted")
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "ARGUMENT_ERROR")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void NetModuleClassContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void NetModuleSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
