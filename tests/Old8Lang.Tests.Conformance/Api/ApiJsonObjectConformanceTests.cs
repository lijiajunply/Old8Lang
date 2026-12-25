namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 类实例转 JSON 的统一取值规则：继承的公开成员输出，私有、受保护与静态成员不输出，元组输出为数组
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiJsonObjectConformanceTests
{
    private const string Classes = """
        class Base {
            public Id:int <- 1
            private secret <- "base"
            protected inner <- 2
        }
        class User : Base {
            public Name <- "bob"
            private own <- 3
            public static Total:int <- 7
            private raw:int <- 4
            public Twice:int { get { return raw * 2 } }
        }
        record Point(X:int, Y:int) { }
        """;

    private const string Expected =
        "[{\"Id\":1,\"Name\":\"bob\",\"Twice\":8},{\"X\":1,\"Y\":2},[1,\"t\"],{\"k\":[{\"Id\":1,\"Name\":\"bob\",\"Twice\":8}]}]\n";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-GLB-070-N2",
            ApiIds = ["API-GLB-070"],
            ScenarioIds = ["API-GLB-070:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = Classes + "\n" + """
                PrintLine(JsonMinify(JsonSerialize({User(), Point(1, 2), (1, "t"), {"k": [User()]}})))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: Expected)
        },
        new ConformanceCase
        {
            CaseId = "API-GLB-073-N2",
            ApiIds = ["API-GLB-073"],
            ScenarioIds = ["API-GLB-073:normal"],
            ScenarioKind = ScenarioKind.SideEffect,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = "import File\n" + Classes + "\n" + """
                JsonSerializeToFile({User(), Point(1, 2), (1, "t"), {"k": [User()]}}, "o8conf-json-object.json")
                PrintLine(JsonMinify(JsonSerialize(JsonDeserializeFromFile("o8conf-json-object.json"))))
                File.DeleteFile("o8conf-json-object.json")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: Expected)
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void JsonObjectContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void JsonObjectSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
