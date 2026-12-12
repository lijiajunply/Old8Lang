using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Assert 静态类方法（API-STC-015..038）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiAssertStaticClassConformanceTests
{
    private const string Anchor = "changes/2026-12-08-测试体系重构方案/test.md";

    private static string[] Dims(string dimension) =>
        [.. Enumerable.Range(15, 24).Select(n => $"API-STC-{n:000}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-STC-ASSERT001-N1",
            ApiIds = ["API-STC-015", "API-STC-016", "API-STC-017", "API-STC-018", "API-STC-019",
                "API-STC-020", "API-STC-021", "API-STC-022", "API-STC-023", "API-STC-024",
                "API-STC-025", "API-STC-026", "API-STC-027", "API-STC-028", "API-STC-029",
                "API-STC-030", "API-STC-031", "API-STC-032", "API-STC-033", "API-STC-034",
                "API-STC-035", "API-STC-036", "API-STC-037", "API-STC-038"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                Assert.Equal(1, 1)
                Assert.NotEqual(1, 2)
                Assert.True(1 < 2)
                Assert.False(1 > 2)
                Assert.Null(null)
                Assert.NotNull(1)
                Assert.Greater(2, 1)
                Assert.GreaterOrEqual(2, 2)
                Assert.Less(1, 2)
                Assert.LessOrEqual(2, 2)
                Assert.Contains("hello world", "lo")
                Assert.NotContains("hello", "zz")
                Assert.StartsWith("hello", "he")
                Assert.EndsWith("hello", "lo")
                Assert.Matches("abc123", "^[a-z]+[0-9]+$")
                Assert.ContainsItem({1, 2, 3}, 2)
                Assert.NotContainsItem({1, 2}, 9)
                Assert.Empty({})
                Assert.NotEmpty({1})
                Assert.Length({1, 2, 3}, 3)
                Assert.Throws(() -> { throw "boom" })
                Assert.NotThrows(() -> { x <- 1 })
                Assert.InstanceOf(1, "Int")
                Assert.NotInstanceOf(1, "String")
                PrintLine("assert-ok")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "assert-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-ASSERT002-N1",
            ApiIds = ["API-STC-015"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                Assert.Equal(1, 2)
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ASSERTION_ERROR",
                exceptionTypeName: "AssertionError",
                messageContains: ["断言失败"])
        },
        new ConformanceCase
        {
            CaseId = "API-STC-ASSERT003-N1",
            ApiIds = [.. Enumerable.Range(15, 24).Select(n => $"API-STC-{n:000}")],
            ScenarioIds = Dims("named_args"),
            ScenarioKind = ScenarioKind.Difference,
            SourceCode = """
                n <- 0
                try { Assert.Equal(expected: 1, actual: 1); n <- n + 1 } catch (x) { }
                try { Assert.NotEqual(notExpected: 1, actual: 2); n <- n + 1 } catch (x) { }
                try { Assert.True(condition: true); n <- n + 1 } catch (x) { }
                try { Assert.False(condition: false); n <- n + 1 } catch (x) { }
                try { Assert.Null(value: null); n <- n + 1 } catch (x) { }
                try { Assert.NotNull(value: 1); n <- n + 1 } catch (x) { }
                try { Assert.Greater(value: 2, other: 1); n <- n + 1 } catch (x) { }
                try { Assert.GreaterOrEqual(value: 2, other: 2); n <- n + 1 } catch (x) { }
                try { Assert.Less(value: 1, other: 2); n <- n + 1 } catch (x) { }
                try { Assert.LessOrEqual(value: 2, other: 2); n <- n + 1 } catch (x) { }
                try { Assert.Contains(text: "hello", substring: "lo"); n <- n + 1 } catch (x) { }
                try { Assert.NotContains(text: "hello", substring: "zz"); n <- n + 1 } catch (x) { }
                try { Assert.StartsWith(text: "hello", prefix: "he"); n <- n + 1 } catch (x) { }
                try { Assert.EndsWith(text: "hello", suffix: "lo"); n <- n + 1 } catch (x) { }
                try { Assert.Matches(text: "abc123", pattern: "^[a-z]+[0-9]+$"); n <- n + 1 } catch (x) { }
                try { Assert.ContainsItem(collection: {1, 2}, item: 2); n <- n + 1 } catch (x) { }
                try { Assert.NotContainsItem(collection: {1, 2}, item: 9); n <- n + 1 } catch (x) { }
                try { Assert.Empty(collection: {}); n <- n + 1 } catch (x) { }
                try { Assert.NotEmpty(collection: {1}); n <- n + 1 } catch (x) { }
                try { Assert.Length(collection: {1, 2}, expectedLength: 2); n <- n + 1 } catch (x) { }
                try { Assert.Throws(action: () -> { throw "b" }); n <- n + 1 } catch (x) { }
                try { Assert.NotThrows(action: () -> { x <- 1 }); n <- n + 1 } catch (x) { }
                try { Assert.InstanceOf(obj: 1, expectedType: "Int"); n <- n + 1 } catch (x) { }
                try { Assert.NotInstanceOf(obj: 1, unexpectedType: "String"); n <- n + 1 } catch (x) { }
                PrintLine("named=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "named=0\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "named=24\n",
                    differenceDocAnchor: Anchor),
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["Assert方法", "未找到"],
                    differenceDocAnchor: Anchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-ASSERT004-N1",
            ApiIds = [.. Enumerable.Range(15, 24).Select(n => $"API-STC-{n:000}")],
            ScenarioIds = Dims("invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                n <- 0
                try { Assert.Equal() } catch (x) { n <- n + 1 }
                try { Assert.NotEqual() } catch (x) { n <- n + 1 }
                try { Assert.True() } catch (x) { n <- n + 1 }
                try { Assert.False() } catch (x) { n <- n + 1 }
                try { Assert.Null() } catch (x) { n <- n + 1 }
                try { Assert.NotNull() } catch (x) { n <- n + 1 }
                try { Assert.Greater() } catch (x) { n <- n + 1 }
                try { Assert.GreaterOrEqual() } catch (x) { n <- n + 1 }
                try { Assert.Less() } catch (x) { n <- n + 1 }
                try { Assert.LessOrEqual() } catch (x) { n <- n + 1 }
                try { Assert.Contains() } catch (x) { n <- n + 1 }
                try { Assert.NotContains() } catch (x) { n <- n + 1 }
                try { Assert.StartsWith() } catch (x) { n <- n + 1 }
                try { Assert.EndsWith() } catch (x) { n <- n + 1 }
                try { Assert.Matches() } catch (x) { n <- n + 1 }
                try { Assert.ContainsItem() } catch (x) { n <- n + 1 }
                try { Assert.NotContainsItem() } catch (x) { n <- n + 1 }
                try { Assert.Empty() } catch (x) { n <- n + 1 }
                try { Assert.NotEmpty() } catch (x) { n <- n + 1 }
                try { Assert.Length() } catch (x) { n <- n + 1 }
                try { Assert.Throws() } catch (x) { n <- n + 1 }
                try { Assert.NotThrows() } catch (x) { n <- n + 1 }
                try { Assert.InstanceOf() } catch (x) { n <- n + 1 }
                try { Assert.NotInstanceOf() } catch (x) { n <- n + 1 }
                PrintLine("invalid=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "invalid=24\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["Assert方法", "未找到"],
                    differenceDocAnchor: Anchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-STC-ASSERT005-N1",
            ApiIds = [.. Enumerable.Range(15, 24).Select(n => $"API-STC-{n:000}")],
            ScenarioIds = Dims("error_behavior"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                n <- 0
                try { Assert.Equal(1, 2) } catch (x) { n <- n + 1 }
                try { Assert.NotEqual(1, 1) } catch (x) { n <- n + 1 }
                try { Assert.True(false) } catch (x) { n <- n + 1 }
                try { Assert.False(true) } catch (x) { n <- n + 1 }
                try { Assert.Null(1) } catch (x) { n <- n + 1 }
                try { Assert.NotNull(null) } catch (x) { n <- n + 1 }
                try { Assert.Greater(1, 2) } catch (x) { n <- n + 1 }
                try { Assert.GreaterOrEqual(1, 2) } catch (x) { n <- n + 1 }
                try { Assert.Less(2, 1) } catch (x) { n <- n + 1 }
                try { Assert.LessOrEqual(2, 1) } catch (x) { n <- n + 1 }
                try { Assert.Contains("hello", "zz") } catch (x) { n <- n + 1 }
                try { Assert.NotContains("hello", "lo") } catch (x) { n <- n + 1 }
                try { Assert.StartsWith("hello", "zz") } catch (x) { n <- n + 1 }
                try { Assert.EndsWith("hello", "zz") } catch (x) { n <- n + 1 }
                try { Assert.Matches("abc", "^[0-9]+$") } catch (x) { n <- n + 1 }
                try { Assert.ContainsItem({1, 2}, 9) } catch (x) { n <- n + 1 }
                try { Assert.NotContainsItem({1, 2}, 2) } catch (x) { n <- n + 1 }
                try { Assert.Empty({1}) } catch (x) { n <- n + 1 }
                try { Assert.NotEmpty({}) } catch (x) { n <- n + 1 }
                try { Assert.Length({1, 2}, 3) } catch (x) { n <- n + 1 }
                try { Assert.Throws(() -> { x <- 1 }) } catch (x) { n <- n + 1 }
                try { Assert.NotThrows(() -> { throw "boom" }) } catch (x) { n <- n + 1 }
                try { Assert.InstanceOf(1, "String") } catch (x) { n <- n + 1 }
                try { Assert.NotInstanceOf(1, "Int") } catch (x) { n <- n + 1 }
                PrintLine("error=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "error=24\n")
        },
        new ConformanceCase
        {
            CaseId = "API-STC-ASSERT006-N1",
            ApiIds = ["API-STC-015", "API-STC-016", "API-STC-017", "API-STC-018", "API-STC-019", "API-STC-020",
                "API-STC-021", "API-STC-022", "API-STC-023", "API-STC-024", "API-STC-025", "API-STC-026",
                "API-STC-027", "API-STC-028", "API-STC-029", "API-STC-030", "API-STC-031", "API-STC-032",
                "API-STC-033", "API-STC-034", "API-STC-035", "API-STC-036", "API-STC-037", "API-STC-038"],
            ScenarioIds = ["API-STC-015:error_behavior"],
            ScenarioKind = ScenarioKind.Normal,
            // 断言失败的异常可被 try/catch 捕获并读取消息；其余断言在正常输入下全部通过。
            SourceCode = """
                caught <- false
                msg <- ""
                try {
                    Assert.Equal(1, 2, "mismatch")
                } catch (e) {
                    caught <- true
                    msg <- e.ToStr()
                }
                r <- msg.Contains("mismatch")
                Assert.Throws(() -> { throw "boom" })
                Assert.NotThrows(() -> { x <- 1 + 1 })
                Assert.ContainsItem({1, 2, 3}, 2)
                Assert.NotContainsItem({1, 2, 3}, 9)
                Assert.Empty({})
                Assert.NotEmpty({1})
                Assert.Length({1, 2, 3}, 3)
                Assert.Matches("abc123", "^[a-z]+[0-9]+$")
                Assert.InstanceOf(123, "Int")
                Assert.NotInstanceOf(123, "String")
                PrintLine(caught.ToStr() + "," + r.ToStr())
                PrintLine("battery-ok")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "true,true\nbattery-ok\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void AssertStaticContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void AssertSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
