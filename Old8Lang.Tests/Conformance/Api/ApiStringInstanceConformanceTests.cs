using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// String 实例方法（API-INS-094..114）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiStringInstanceConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-INS-S001-N1",
            ApiIds = ["API-INS-094", "API-INS-095", "API-INS-096", "API-INS-097", "API-INS-098",
                "API-INS-099", "API-INS-100"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                s <- "Hello World"
                PrintLine("count=" + s.Count().ToStr())
                PrintLine("sub=" + s.Substring(1, 4) + "|sub2=" + s.Substring(6))
                PrintLine("replace=" + s.Replace("World", "O8"))
                sp <- "a,b,c".Split(",")
                PrintLine("split=" + sp.Count().ToStr() + ":" + sp[0] + sp[2])
                PrintLine("case=" + s.ToUpper() + "," + s.ToLower())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "count=11\nsub=ello|sub2=World\nreplace=Hello O8\nsplit=3:ac\ncase=HELLO WORLD,hello world\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-S002-N1",
            ApiIds = ["API-INS-101", "API-INS-102", "API-INS-103", "API-INS-104", "API-INS-105",
                "API-INS-106", "API-INS-107", "API-INS-108", "API-INS-109", "API-INS-110",
                "API-INS-111", "API-INS-112", "API-INS-113", "API-INS-114"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                s <- "Hello World"
                PrintLine("trim=" + "  x  ".Trim() + "|ts=" + "  x  ".TrimStart() + "|te=" + "  x  ".TrimEnd())
                PrintLine("contains=" + s.Contains("lo").ToStr() + "," + s.Contains("zz").ToStr())
                PrintLine("index=" + s.IndexOf("o").ToStr())
                PrintLine("startend=" + s.StartsWith("He").ToStr() + "," + s.EndsWith("ld").ToStr())
                PrintLine("pad=" + "x".PadLeft(3) + "|" + "x".PadRight(3, "*") + "|")
                PrintLine("reverse=" + "abc".Reverse())
                ca <- "ab".ToCharArray()
                PrintLine("chars=" + ca.Count().ToStr() + ":" + ca[0].ToStr() + ca[1].ToStr())
                PrintLine("repeat=" + "ab".Repeat(3))
                PrintLine("b64=" + "hi".ToBase64() + "|from=" + "aGk=".FromBase64())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "trim=x|ts=x  |te=  x\ncontains=true,false\nindex=4\nstartend=true,true\npad=  x|x**|\nreverse=cba\nchars=2:ab\nrepeat=ababab\nb64=aGk=|from=hi\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void StringInstanceContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void StringSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
