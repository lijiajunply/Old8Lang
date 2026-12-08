using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Thread 实例方法（API-INS-208..214）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiThreadInstanceConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-INS-THR001-N1",
            ApiIds = ["API-INS-208", "API-INS-209", "API-INS-210", "API-INS-211", "API-INS-212",
                "API-INS-213", "API-INS-214"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                func work() -> int {
                    return 7
                }
                func nothing() -> void {
                }
                t1 <- spawn(work)
                t1.Start()
                PrintLine("join=" + t1.Join().ToStr())
                PrintLine("alive=" + t1.IsAlive().ToStr())
                t2 <- spawn(nothing)
                t2.Start()
                t2.Cancel()
                PrintLine("cancel-ok")
                t3 <- spawn(work).Retry(2)
                t3.Start()
                PrintLine("retry=" + t3.Join().ToStr())
                t4 <- spawn(work)
                t4.Start()
                t5 <- t4.WithTimeout(1000)
                t5.Start()
                PrintLine("timeout=" + t5.Join().ToStr())
                t6 <- spawn(nothing)
                t6.Start()
                t7 <- t6.Then((r:int) -> spawn(nothing))
                t7.Start()
                PrintLine("then-ok")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "join=7\nalive=false\ncancel-ok\nretry=7\ntimeout=7\nthen-ok\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ThreadInstanceContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ThreadSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
