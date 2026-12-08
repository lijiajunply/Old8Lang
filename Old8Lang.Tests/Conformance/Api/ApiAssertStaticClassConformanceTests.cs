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
