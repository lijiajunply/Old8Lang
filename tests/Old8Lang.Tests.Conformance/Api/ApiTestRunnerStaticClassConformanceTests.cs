using System.Text.RegularExpressions;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// TestRunner 静态类方法（API-STC-039..051）公共行为契约。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiTestRunnerStaticClassConformanceTests
{
    private const string Anchor = "changes/2026-12-08-测试体系重构方案/test.md";
    private const string SummarySeparator = "============================================================";
    private const string DetailedSeparator = "------------------------------------------------------------";

    private static readonly string ExpectedReportStdout = string.Join("\n",
    [
        "",
        SummarySeparator,
        "测试结果摘要",
        SummarySeparator,
        "总测试数: 1",
        "通过: 1",
        "失败: 0",
        "总耗时: #ms",
        SummarySeparator,
        "",
        "详细测试结果:",
        DetailedSeparator,
        "✓ 通过 | suite > t1 (#ms)",
        DetailedSeparator,
        "",
        "详细测试结果:",
        DetailedSeparator,
        "✓ 通过 | suite > t1 (#ms)",
        DetailedSeparator,
        "",
        SummarySeparator,
        "测试结果摘要",
        SummarySeparator,
        "总测试数: 1",
        "通过: 1",
        "失败: 0",
        "总耗时: #ms",
        SummarySeparator,
        ""
    ]);

    private static string[] Dims(string[] apiIds, string dimension) =>
        [.. apiIds.Select(id => $"{id}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-STC-TR001-N1",
            ApiIds = ["API-STC-039", "API-STC-040", "API-STC-041", "API-STC-042", "API-STC-043",
                "API-STC-044", "API-STC-045", "API-STC-046", "API-STC-047"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                TestRunner.Clear()
                TestRunner.Describe("suite", () -> {
                    TestRunner.It("t1", () -> { x <- 1 })
                    TestRunner.Test("t2", () -> { z <- 3 })
                })
                PrintLine("suites=" + TestRunner.GetSuiteCount().ToStr())
                PrintLine("tests=" + TestRunner.GetTestCount().ToStr())
                r <- TestRunner.RunTest("solo", () -> { w <- 1 })
                PrintLine("runone=" + r["passed"].ToStr())
                all <- TestRunner.RunAll()
                PrintLine("runall=" + all.Count().ToStr())
                st <- TestRunner.GetStatistics(all)
                PrintLine("statkeys=" + st.Count().ToStr())
                PrintLine("runsuite=" + TestRunner.RunSuite("suite").Count().ToStr())
                TestRunner.Clear()
                PrintLine("after-clear=" + TestRunner.GetTestCount().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "suites=1\ntests=2\nrunone=true\nrunall=2\nstatkeys=7\nrunsuite=0\nafter-clear=0\n"),
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TR002-N1",
            ApiIds = ["API-STC-048", "API-STC-049", "API-STC-050"],
            ScenarioIds = Dims(["API-STC-048", "API-STC-049", "API-STC-050"], "normal"),
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                TestRunner.Clear()
                TestRunner.Describe("suite", () -> {
                    TestRunner.It("t1", () -> { x <- 1 })
                })
                all <- TestRunner.RunAll()
                TestRunner.PrintSummary(all)
                TestRunner.PrintDetailed(all)
                TestRunner.RunAllWithReport()
                """,
            CommonExpectation = ModeExpectation.Success(customVerifier: VerifyNormalizedReport),
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TR003-N1",
            ApiIds = ["API-STC-051"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                s <- TestRunner.GetStatistics([])
                PrintLine("stats=" + s.ToString())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "stats={\"total\": 0, \"passed\": 0, \"failed\": 0, \"totalTime\": 0, \"avgTime\": 0, \"minTime\": 0, \"maxTime\": 0}\n"),
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TR004-N1",
            ApiIds = ["API-STC-039", "API-STC-040", "API-STC-041", "API-STC-042", "API-STC-044"],
            ScenarioIds = Dims(["API-STC-039", "API-STC-040", "API-STC-041", "API-STC-042", "API-STC-044"], "named_args"),
            ScenarioKind = ScenarioKind.Difference,
            SourceCode = """
                n <- 0
                try { TestRunner.Clear() } catch x { }
                try {
                    TestRunner.Describe(name: "s", body: () -> {
                        try { TestRunner.It(name: "t", body: () -> { }); n <- n + 1 } catch x { }
                        try { TestRunner.Test(name: "t2", body: () -> { }); n <- n + 1 } catch x { }
                    })
                    n <- n + 1
                } catch x { }
                try {
                    TestRunner.Describe(name: "s2", body: () -> { })
                    n <- n + 1
                } catch x { }
                try { TestRunner.RunTest(name: "solo", body: () -> { }); n <- n + 1 } catch x { }
                try { TestRunner.RunSuite(suiteName: "s2"); n <- n + 1 } catch x { }
                PrintLine("n=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "n=0\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // 静态类在 IL/VM 编译期解析：未知命名参数直接编译失败，解释器则是运行期逐条捕获。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "ARGUMENT_ERROR",
                    messageContains: ["没有名为 'name' 的参数"],
                    differenceDocAnchor: Anchor),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "ARGUMENT_ERROR",
                    messageContains: ["没有名为 'name' 的参数"],
                    differenceDocAnchor: Anchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TR005-N1",
            ApiIds = ["API-STC-048"],
            ScenarioIds = ["API-STC-048:named_args"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                TestRunner.PrintSummary(results: [])
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "\n============================================================\n测试结果摘要\n============================================================\n总测试数: 0\n通过: 0\n失败: 0\n总耗时: 0ms\n============================================================\nunreachable\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TR006-N1",
            ApiIds = ["API-STC-049"],
            ScenarioIds = ["API-STC-049:named_args"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                TestRunner.PrintDetailed(results: [])
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "\n详细测试结果:\n------------------------------------------------------------\n------------------------------------------------------------\nunreachable\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TR007-N1",
            ApiIds = ["API-STC-051"],
            ScenarioIds = ["API-STC-051:named_args"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                TestRunner.GetStatistics(results: [])
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "unreachable\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TR008-N1",
            ApiIds = [.. Enumerable.Range(39, 13).Select(n => $"API-STC-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(39, 13).Select(n => $"API-STC-{n:000}")], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                n <- 0
                try { TestRunner.Describe("a", () -> { }, 1) } catch x { n <- n + 1 }
                try { TestRunner.It("a", () -> { }, 1) } catch x { n <- n + 1 }
                try { TestRunner.Test("a", () -> { }, 1) } catch x { n <- n + 1 }
                try { TestRunner.RunTest("a", () -> { }, 1) } catch x { n <- n + 1 }
                try { TestRunner.RunAll(1) } catch x { n <- n + 1 }
                try { TestRunner.RunSuite("a", 1) } catch x { n <- n + 1 }
                try { TestRunner.Clear(1) } catch x { n <- n + 1 }
                try { TestRunner.GetSuiteCount(1) } catch x { n <- n + 1 }
                try { TestRunner.GetTestCount(1) } catch x { n <- n + 1 }
                try { TestRunner.PrintSummary([], 1) } catch x { n <- n + 1 }
                try { TestRunner.PrintDetailed([], 1) } catch x { n <- n + 1 }
                try { TestRunner.RunAllWithReport(1) } catch x { n <- n + 1 }
                try { TestRunner.GetStatistics([], 1) } catch x { n <- n + 1 }
                PrintLine("inv=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "inv=13\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TR009-N1",
            ApiIds = [
                "API-STC-039", "API-STC-040", "API-STC-041", "API-STC-042", "API-STC-043",
                "API-STC-044", "API-STC-045", "API-STC-046", "API-STC-047", "API-STC-051"],
            ScenarioIds = Dims(
                [
                    "API-STC-039", "API-STC-040", "API-STC-041", "API-STC-042", "API-STC-043",
                    "API-STC-044", "API-STC-045", "API-STC-046", "API-STC-047", "API-STC-051"
                ],
                "error_behavior"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                TestRunner.Clear()
                TestRunner.Describe("s", () -> {
                    TestRunner.It("ok", () -> { x <- 1 })
                    TestRunner.Test("bad", () -> { throw "boom" })
                })
                all <- TestRunner.RunAll()
                st <- TestRunner.GetStatistics(all)
                PrintLine("total=" + st["total"].ToStr() + "|passed=" + st["passed"].ToStr() + "|failed=" + st["failed"].ToStr())
                PrintLine("suites=" + TestRunner.GetSuiteCount().ToStr() + "|tests=" + TestRunner.GetTestCount().ToStr())
                PrintLine("suite=" + TestRunner.RunSuite("s").Count().ToStr())
                r <- TestRunner.RunTest("solo", () -> { throw "boom" })
                PrintLine("runtest=" + r["passed"].ToStr())
                TestRunner.Clear()
                PrintLine("cleared=" + TestRunner.GetTestCount().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "total=2|passed=1|failed=1\nsuites=1|tests=2\nsuite=0\nruntest=false\ncleared=0\n"),
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TR010-N1",
            ApiIds = ["API-STC-079"],
            ScenarioIds = ["API-STC-079:normal", "API-STC-079:named_args"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Point { public X:int <- 3 }
                TestRunner.Clear()
                TestRunner.Describe("s", () -> {
                    TestRunner.Each("展开", [[1, 2], {3, 4}, (5, 6)], (a, b) -> { PrintLine(a + b) })
                    TestRunner.Each("单值", ["x", null, 1.5], (v) -> { PrintLine(v ?? "空") })
                    TestRunner.Each("对象", [Point()], (p) -> { PrintLine(p.X) })
                    TestRunner.Each("整体", [[[7, 8]]], (list) -> { PrintLine(list.Length) })
                    TestRunner.Each("默认", [[1]], (a, b <- 9) -> { PrintLine(a + b) })
                    TestRunner.Each(testAction: (v) -> { PrintLine(v) }, cases: (10, 11), testName: "命名")
                })
                for r in TestRunner.RunAll() {
                    PrintLine(r["testName"].ToStr() + "|" + r["passed"].ToStr())
                }
                TestRunner.Clear()
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "3\n7\n11\nx\n空\n1.5\n3\n2\n10\n10\n11\n" +
                        "s > 展开 #1 [1, 2]|true\ns > 展开 #2 [3, 4]|true\ns > 展开 #3 (5, 6)|true\n" +
                        "s > 单值 #1 \"x\"|true\ns > 单值 #2 null|true\ns > 单值 #3 1.5|true\n" +
                        "s > 对象 #1 Point|true\ns > 整体 #1 [[7, 8]]|true\ns > 默认 #1 [1]|true\n" +
                        "s > 命名 #1 10|true\ns > 命名 #2 11|true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TR011-N1",
            ApiIds = ["API-STC-079"],
            ScenarioIds = ["API-STC-079:error_behavior"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                async func Later(a, b) {
                    await Task.Delay(1)
                    Assert.Equal(a, b)
                }
                TestRunner.Clear()
                TestRunner.Describe("s", () -> {
                    TestRunner.Each("失败", [1, 2, 3], (v) -> { Assert.NotEqual(2, v) })
                    TestRunner.Each("个数", [[1], [1, 2], [1, 2, 3]], (a, b) -> { })
                    TestRunner.Each("异步", [[1, 1], [1, 2]], Later)
                })
                summary <- ""
                for r in TestRunner.RunAll() {
                    summary <- summary + r["passed"].ToStr() + ","
                }
                PrintLine(summary)
                PrintLine(TestRunner.GetTestCount())
                TestRunner.Clear()
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "true,false,true,false,true,false,true,false,\n8\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-TR012-N1",
            ApiIds = ["API-STC-079"],
            ScenarioIds = ["API-STC-079:invalid_args_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                func CodeOf(action) {
                    try {
                        action()
                        return "accepted"
                    } catch e {
                        return e.ErrorCode
                    }
                }
                TestRunner.Clear()
                PrintLine(CodeOf(() -> { TestRunner.Each("外", [1], (a) -> { }) }))
                TestRunner.Describe("s", () -> {
                    PrintLine(CodeOf(() -> { TestRunner.Each("空", [], (a) -> { }) }))
                    PrintLine(CodeOf(() -> { TestRunner.Each("数字", 5, (a) -> { }) }))
                    PrintLine(CodeOf(() -> { TestRunner.Each("文字", "ab", (a) -> { }) }))
                    PrintLine(CodeOf(() -> { TestRunner.Each("少", [1]) }))
                    PrintLine(CodeOf(() -> { TestRunner.Each(1, [1], (a) -> { }) }))
                    PrintLine(CodeOf(() -> { TestRunner.Each("非函数", [1], 5) }))
                })
                PrintLine(TestRunner.GetTestCount())
                TestRunner.Clear()
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "INVALID_OPERATION_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\n" +
                        "TYPE_ERROR\nTYPE_ERROR\n0\n")
        }
    ];

    private static string? VerifyNormalizedReport(ModeExecutionResult execution)
    {
        var normalized = Regex.Replace(execution.Stdout, @"\d+ms", "#ms");
        if (string.Equals(normalized, ExpectedReportStdout, StringComparison.Ordinal))
        {
            return null;
        }

        return $"TestRunner 报告 stdout 不匹配（耗时已归一化）。预期: \"{Escape(ExpectedReportStdout)}\"，实际: \"{Escape(normalized)}\"";
    }

    private static string Escape(string text) => text.Replace("\n", "\\n");

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void TestRunnerStaticContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void TestRunnerSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
