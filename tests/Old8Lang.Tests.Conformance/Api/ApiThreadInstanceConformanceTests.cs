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
                t6 <- spawn(work)
                t6.Start()
                t7 <- t6.Then((r:int) -> spawn(work))
                t7.Start()
                t7.Join()
                PrintLine("then-ok")
                """,
            IsolationLevel = IsolationLevel.OutOfProcess,
            CommonExpectation = ModeExpectation.Success(
                stdout: "join=7\nalive=false\ncancel-ok\nretry=7\ntimeout=7\nthen-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-THR002-N1",
            ApiIds = ["API-INS-208", "API-INS-209", "API-INS-210", "API-INS-211", "API-INS-212",
                "API-INS-213", "API-INS-214"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["API-INS-208:normal", "API-INS-209:normal", "API-INS-210:normal",
                "API-INS-211:normal", "API-INS-212:normal", "API-INS-213:normal", "API-INS-214:normal"],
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
                t2 <- spawn(work).Retry(1)
                t2.Start()
                PrintLine("retry=" + t2.Join().ToStr())
                t3 <- spawn(work)
                t3.Start()
                t4 <- t3.WithTimeout(1000)
                t4.Start()
                PrintLine("timeout=" + t4.Join().ToStr())
                t5 <- spawn(work)
                t5.Start()
                t6 <- t5.Then((r:int) -> spawn(work))
                t6.Start()
                t6.Join()
                PrintLine("then-ok")
                t7 <- spawn(nothing)
                t7.Start()
                t7.Cancel()
                PrintLine("cancel-ok")
                """,
            IsolationLevel = IsolationLevel.OutOfProcess,
            CommonExpectation = ModeExpectation.Success(
                stdout: "join=7\nalive=false\nretry=7\ntimeout=7\nthen-ok\ncancel-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-THR003-N1",
            ApiIds = ["API-INS-208", "API-INS-209", "API-INS-210", "API-INS-211", "API-INS-212",
                "API-INS-213", "API-INS-214"],
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = ["API-INS-208:boundary", "API-INS-209:boundary", "API-INS-210:boundary",
                "API-INS-211:boundary", "API-INS-212:boundary", "API-INS-213:boundary", "API-INS-214:boundary"],
            SourceCode = """
                func work() -> int {
                    return 7
                }
                func nothing() -> void {
                }
                t1 <- spawn(work)
                t1.Start()
                r1 <- t1.Join()
                r2 <- t1.Join()
                PrintLine("join2=" + r1.ToStr() + "," + r2.ToStr())
                PrintLine("aliveAfter=" + t1.IsAlive().ToStr())
                t2 <- spawn(work)
                t2.Start()
                t2.Cancel()
                PrintLine("cancelAfter=" + t2.Join().ToStr())
                t3 <- spawn(work).Retry(0)
                t3.Start()
                PrintLine("retry0=" + t3.Join().ToStr())
                t4 <- spawn(work)
                t4.Start()
                t5 <- t4.WithTimeout(0)
                try {
                  t5.Start()
                  PrintLine("timeout0=" + t5.Join().ToStr())
                } catch (e) {
                  PrintLine("timeout0-err")
                }
                t6 <- spawn(nothing)
                t6.Start()
                t6.Join()
                t6.Cancel()
                PrintLine("cancelJoined=ok")
                t7 <- spawn(work)
                t7.Start()
                PrintLine("joinTwice=" + t7.Join().ToStr() + "," + t7.Join().ToStr())
                """,
            IsolationLevel = IsolationLevel.OutOfProcess,
            CommonExpectation = ModeExpectation.Success(
                stdout: "join2=7,7\naliveAfter=false\ncancelAfter=7\nretry0=7\ntimeout0=7\ncancelJoined=ok\njoinTwice=7,7\n")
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
