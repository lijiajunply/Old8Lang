using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// ColorfulTerminal 模块方法（API-MOD-144..147）公共行为契约。stdout 被重定向时
/// Colorful.Console 输出纯文本，ASCII 艺术字为固定帧，可精确比对三模式输出。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiColorfulTerminalModuleConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-COLOR001-N1",
            ApiIds = ["API-MOD-144", "API-MOD-145", "API-MOD-146", "API-MOD-147"],
            ScenarioKind = ScenarioKind.SideEffect,
            EnvironmentDependencies = ["interactive_console"],
            SourceCode = """
                import ColorfulTerminal
                ColorfulTerminal.PrintColorful("A", "Red")
                ColorfulTerminal.PrintLineColorful("B", "Green")
                ColorfulTerminal.PrintAscii("A")
                ColorfulTerminal.PrintAsciiColorful("B", "Blue")
                PrintLine("ct-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "AB\n" +
                        "   ___ \n  / _ |\n / __ |\n/_/ |_|\n       \n\n" +
                        "   ___ \n  / _ )\n / _  |\n/____/ \n       \n\n" +
                        "ct-done\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ColorfulTerminalModuleContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ColorfulTerminalSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
