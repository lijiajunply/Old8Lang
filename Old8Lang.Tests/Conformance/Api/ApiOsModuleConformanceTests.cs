using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// OS 模块方法（API-MOD-001..002）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiOsModuleConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-OS001-N1",
            ApiIds = ["API-MOD-001", "API-MOD-002"],
            ScenarioKind = ScenarioKind.SideEffect,
            EnvironmentDependencies = ["os_shell"],
            SourceCode = """
                import OS
                info <- OS.OsInfo()
                PrintLine("info=" + (info.Contains("MachineName") && info.Contains("UserName")).ToStr())
                PrintLine("proc=" + OS.Process("printf os-proc"))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "info=true\nproc=os-proc\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void OsModuleContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void OsSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
