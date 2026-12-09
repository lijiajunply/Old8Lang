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
    private static readonly string[] NormalDims = ["API-MOD-001:normal", "API-MOD-002:normal"];
    private static readonly string[] AliasDims = ["API-MOD-001:import_alias_and_selective", "API-MOD-002:import_alias_and_selective"];
    private static readonly string[] InvalidDims = ["API-MOD-001:invalid_args_negative", "API-MOD-002:invalid_args_negative"];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-OS001-N1",
            ApiIds = ["API-MOD-001", "API-MOD-002"],
            ScenarioIds = NormalDims,
            ScenarioKind = ScenarioKind.SideEffect,
            EnvironmentDependencies = ["os_shell"],
            SourceCode = """
                import OS
                info <- OS.OsInfo()
                PrintLine("info=" + (info.Contains("MachineName") && info.Contains("UserName")).ToStr())
                PrintLine("proc=" + OS.Process("printf os-proc"))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "info=true\nproc=os-proc\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-OS002-N1",
            ApiIds = ["API-MOD-001", "API-MOD-002"],
            ScenarioIds = AliasDims,
            ScenarioKind = ScenarioKind.Normal,
            EnvironmentDependencies = ["os_shell"],
            SourceCode = """
                import OS as O
                import { Process } from OS
                info <- O.OsInfo()
                PrintLine("info=" + (info.Contains("MachineName") && info.Contains("UserName")).ToStr())
                PrintLine("proc=" + O.Process("printf os-alias"))
                PrintLine("sel=" + Process("printf sel"))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "info=true\nproc=os-alias\nsel=sel\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-OS003-N1",
            ApiIds = ["API-MOD-001", "API-MOD-002"],
            ScenarioIds = InvalidDims,
            ScenarioKind = ScenarioKind.Error,
            EnvironmentDependencies = ["os_shell"],
            SourceCode = """
                import OS
                n <- 0
                try { OS.Process() } catch (x) { n <- n + 1 }
                try { OS.OsInfo(1) } catch (x) { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "arity=2\n")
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
