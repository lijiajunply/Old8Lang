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
    private static string[] Dims(int[] numbers, string dimension) =>
        [.. numbers.Select(n => $"API-MOD-{n:000}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-COLOR001-N1",
            ApiIds = ["API-MOD-144", "API-MOD-145", "API-MOD-146", "API-MOD-147"],
            ScenarioIds = Dims([144, 145, 146, 147], "normal"),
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
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-COLOR002-N1",
            ApiIds = ["API-MOD-144", "API-MOD-145", "API-MOD-146", "API-MOD-147"],
            ScenarioIds = Dims([144, 145, 146, 147], "import_alias_and_selective"),
            ScenarioKind = ScenarioKind.Normal,
            EnvironmentDependencies = ["interactive_console"],
            SourceCode = """
                import ColorfulTerminal as CT
                import { PrintAscii } from ColorfulTerminal
                CT.PrintColorful("A", "Red")
                CT.PrintLineColorful("B", "Green")
                PrintAscii("A")
                CT.PrintAsciiColorful("B", "Blue")
                PrintLine("ct-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "AB\n" +
                        "   ___ \n  / _ |\n / __ |\n/_/ |_|\n       \n\n" +
                        "   ___ \n  / _ )\n / _  |\n/____/ \n       \n\n" +
                        "ct-done\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-COLOR003-N1",
            ApiIds = ["API-MOD-144", "API-MOD-145", "API-MOD-146", "API-MOD-147"],
            ScenarioIds = Dims([144, 145, 146, 147], "boundary"),
            ScenarioKind = ScenarioKind.Boundary,
            EnvironmentDependencies = ["interactive_console"],
            SourceCode = """
                import ColorfulTerminal
                ColorfulTerminal.PrintColorful("", "Red")
                PrintLine("empty-color-done")
                ColorfulTerminal.PrintLineColorful("", "Green")
                ColorfulTerminal.PrintAscii("")
                PrintLine("empty-ascii-done")
                ColorfulTerminal.PrintAsciiColorful("", "Blue")
                PrintLine("done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "empty-color-done\n\n\n\n\n\n\n\nempty-ascii-done\n\n\n\n\n\n\ndone\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-COLOR004-N1",
            ApiIds = ["API-MOD-144", "API-MOD-145", "API-MOD-146", "API-MOD-147"],
            ScenarioIds = Dims([144, 145, 146, 147], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            EnvironmentDependencies = ["interactive_console"],
            SourceCode = """
                import ColorfulTerminal
                n <- 0
                try { ColorfulTerminal.PrintColorful() } catch (x) { n <- n + 1 }
                try { ColorfulTerminal.PrintLineColorful() } catch (x) { n <- n + 1 }
                try { ColorfulTerminal.PrintAscii() } catch (x) { n <- n + 1 }
                try { ColorfulTerminal.PrintAsciiColorful() } catch (x) { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "arity=4\n")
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
