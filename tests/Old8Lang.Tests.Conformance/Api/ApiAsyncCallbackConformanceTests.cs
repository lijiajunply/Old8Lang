namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// TestRunner / Assert 回调产生异步任务时的公共契约：任务结束后才判定结果，三模式一致。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiAsyncCallbackConformanceTests
{
    private const string AsyncHelpers = """
        async func bad():int {
            await Task.Delay(1)
            throw "boom"
        }
        async func good():int {
            await Task.Delay(1)
            return 1
        }

        """;

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-STC-ASYNC001-E1",
            ApiIds = ["API-STC-039", "API-STC-040", "API-STC-041", "API-STC-043"],
            ScenarioIds = ["API-STC-039:error_behavior", "API-STC-040:error_behavior", "API-STC-041:error_behavior", "API-STC-043:error_behavior"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = AsyncHelpers + """
                TestRunner.Clear()
                TestRunner.Describe("s", () -> {
                    TestRunner.It("await-then-fail", async () -> {
                        await Task.Delay(1)
                        Assert.Equal(1, 2)
                    })
                    TestRunner.Test("fail-at-once", async () -> { Assert.Equal(1, 2) })
                    TestRunner.It("async-pass", async () -> {
                        await Task.Delay(1)
                        Assert.Equal(1, 1)
                    })
                    TestRunner.It("named-async-fail", bad)
                    TestRunner.It("named-async-pass", good)
                    TestRunner.It("returns-failed-task", () -> bad())
                    TestRunner.It("returns-good-task", () -> good())
                    TestRunner.It("returns-value", () -> 5)
                })
                for r in TestRunner.RunAll() { PrintLine(r["testName"] + "=" + r["passed"].ToStr()) }
                TestRunner.Clear()
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "s > await-then-fail=false\ns > fail-at-once=false\ns > async-pass=true\n" +
                        "s > named-async-fail=false\ns > named-async-pass=true\n" +
                        "s > returns-failed-task=false\ns > returns-good-task=true\ns > returns-value=true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-ASYNC002-E1",
            ApiIds = ["API-STC-042"],
            ScenarioIds = ["API-STC-042:error_behavior"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = AsyncHelpers + """
                a <- TestRunner.RunTest("a", async () -> {
                    await Task.Delay(1)
                    Assert.Equal(1, 2, "期望相等")
                })
                Assert.Contains(a["errorMessage"], "期望相等")
                PrintLine("async=" + a["passed"].ToStr())
                b <- TestRunner.RunTest("b", () -> bad())
                Assert.Contains(b["errorMessage"], "boom")
                PrintLine("task=" + b["passed"].ToStr())
                c <- TestRunner.RunTest("c", () -> good())
                PrintLine("good=" + c["passed"].ToStr())
                d <- TestRunner.RunTest("d", () -> Task.Delay(1))
                PrintLine("delay=" + d["passed"].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "async=false\ntask=false\ngood=true\ndelay=true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-ASYNC003-E1",
            ApiIds = ["API-STC-035", "API-STC-036"],
            ScenarioIds = ["API-STC-035:error_behavior", "API-STC-036:error_behavior"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = AsyncHelpers + """
                func check(name, action) {
                    try {
                        action()
                        PrintLine(name + "=ok")
                    } catch e {
                        PrintLine(name + "=" + e.ErrorCode)
                    }
                }
                check("throws-async", () -> { Assert.Throws(async () -> { throw "x" }) })
                check("throws-task", () -> { Assert.Throws(() -> bad()) })
                check("throws-good", () -> { Assert.Throws(() -> good()) })
                check("notthrows-async", () -> { Assert.NotThrows(async () -> { throw "x" }) })
                check("notthrows-task", () -> { Assert.NotThrows(() -> bad()) })
                check("notthrows-good", () -> { Assert.NotThrows(async () -> { await Task.Delay(1) }) })
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "throws-async=ok\nthrows-task=ok\nthrows-good=ASSERTION_ERROR\n" +
                        "notthrows-async=ASSERTION_ERROR\nnotthrows-task=ASSERTION_ERROR\nnotthrows-good=ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-ASYNC004-E1",
            ApiIds = ["API-STC-039", "API-STC-046"],
            ScenarioIds = ["API-STC-039:error_behavior", "API-STC-046:error_behavior"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = AsyncHelpers + """
                TestRunner.Clear()
                TestRunner.Describe("kept", () -> { TestRunner.It("t", () -> { x <- 1 }) })
                try {
                    TestRunner.Describe("async", async () -> {
                        await Task.Delay(1)
                        TestRunner.It("lost", () -> { Assert.Equal(1, 2) })
                    })
                    PrintLine("async accepted")
                } catch e { PrintLine("async=" + e.ErrorCode) }
                try {
                    TestRunner.Describe("task", () -> {
                        TestRunner.It("partial", () -> { x <- 1 })
                        TestRunner.Describe("nested", () -> { TestRunner.It("n", () -> { x <- 1 }) })
                        return good()
                    })
                    PrintLine("task accepted")
                } catch e { PrintLine("task=" + e.ErrorCode) }
                PrintLine("suites=" + TestRunner.GetSuiteCount().ToStr() + "|tests=" + TestRunner.GetTestCount().ToStr())
                TestRunner.Clear()
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "async=ARGUMENT_ERROR\ntask=ARGUMENT_ERROR\nsuites=1|tests=1\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void AsyncCallbackContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void AsyncCallbackSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
