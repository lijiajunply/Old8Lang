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
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-TERM001-N1",
            ApiIds = ["API-MOD-034", "API-MOD-036", "API-MOD-038"],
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
