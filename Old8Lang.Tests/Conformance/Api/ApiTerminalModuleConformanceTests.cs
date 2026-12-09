using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Terminal 模块方法（API-MOD-034..038）公共行为契约。标题、单字符读取与蜂鸣在重定向环境下可验证；
/// 按键读取要求真实交互控制台，Windows 专用蜂鸣单列未执行。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiTerminalModuleConformanceTests
{
    private static readonly string[] NormalDims =
        ["API-MOD-034:normal", "API-MOD-036:normal", "API-MOD-038:normal"];
    private static readonly string[] AliasDims =
        ["API-MOD-034:import_alias_and_selective", "API-MOD-036:import_alias_and_selective", "API-MOD-038:import_alias_and_selective"];
    private static readonly string[] InvalidDims =
        ["API-MOD-034:invalid_args_negative", "API-MOD-036:invalid_args_negative", "API-MOD-038:invalid_args_negative"];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-TERM001-N1",
            ApiIds = ["API-MOD-034", "API-MOD-036", "API-MOD-038"],
            ScenarioIds = NormalDims,
            ScenarioKind = ScenarioKind.SideEffect,
            EnvironmentDependencies = ["interactive_console"],
            StandardInput = "x",
            SourceCode = """
                import Terminal
                Terminal.Title("o8conf")
                PrintLine("title-ok")
                PrintLine("read=" + Terminal.ReadAscii().ToStr())
                Terminal.Beep()
                PrintLine("beep-ok")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "title-ok\nread=120\nbeep-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TERM002-N1",
            ApiIds = ["API-MOD-034", "API-MOD-036", "API-MOD-038"],
            ScenarioIds = AliasDims,
            ScenarioKind = ScenarioKind.Normal,
            EnvironmentDependencies = ["interactive_console"],
            StandardInput = "x",
            SourceCode = """
                import Terminal as T
                import { Title } from Terminal
                Title("o8conf-sel")
                T.Title("o8conf")
                PrintLine("title-ok")
                PrintLine("read=" + T.ReadAscii().ToStr())
                T.Beep()
                PrintLine("beep-ok")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "title-ok\nread=120\nbeep-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TERM003-N1",
            ApiIds = ["API-MOD-036", "API-MOD-038"],
            ScenarioIds = ["API-MOD-036:boundary", "API-MOD-038:boundary"],
            ScenarioKind = ScenarioKind.Boundary,
            EnvironmentDependencies = ["interactive_console"],
            StandardInput = "",
            SourceCode = """
                import Terminal
                PrintLine("eof=" + Terminal.ReadAscii().ToStr())
                Terminal.Title("")
                PrintLine("emptyTitle=ok")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "eof=-1\nemptyTitle=ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TERM004-N1",
            ApiIds = ["API-MOD-034", "API-MOD-036", "API-MOD-038"],
            ScenarioIds = InvalidDims,
            ScenarioKind = ScenarioKind.Error,
            EnvironmentDependencies = ["interactive_console"],
            StandardInput = "",
            SourceCode = """
                import Terminal
                n <- 0
                try { Terminal.Beep(1) } catch (x) { n <- n + 1 }
                try { Terminal.ReadAscii(1) } catch (x) { n <- n + 1 }
                try { Terminal.Title() } catch (x) { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "arity=3\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void TerminalModuleContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// ReadKey 需要未重定向的真实控制台（Console.ReadKey 拒绝重定向输入）；
    /// BeepWindow 标注 SupportedOSPlatform("windows")，在 macOS/Linux 抛 PlatformNotSupportedException。
    /// </summary>
    [Fact]
    public void InteractiveAndWindowsOnlyEntries_AreDeclaredUnexecuted()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-MOD-035"] = "BeepWindow(tone, duration)：Windows 专用，非 Windows 平台抛 PlatformNotSupportedException。",
            ["API-MOD-037"] = "ReadKey()：要求真实交互控制台，重定向 stdin 时宿主抛 InvalidOperationException。"
        };
        Assert.Equal(2, declared.Count);
        Assert.DoesNotContain(Cases, c => c.ApiIds.Any(declared.ContainsKey));
    }

    [Fact]
    public void TerminalSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
