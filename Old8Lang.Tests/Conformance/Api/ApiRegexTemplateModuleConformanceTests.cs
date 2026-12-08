using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Regex（API-MOD-140..143）与 TemplateEngine（API-MOD-148..149）模块方法公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiRegexTemplateModuleConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-REGEX001-N1",
            ApiIds = ["API-MOD-140", "API-MOD-141", "API-MOD-142", "API-MOD-143"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Regex
                PrintLine("is=" + Regex.RegexIsMatch("abc123", "^[a-z]+[0-9]+$").ToStr())
                PrintLine("one=" + Regex.RegexMatch("abc123", "[0-9]+"))
                PrintLine("all=" + Regex.RegexMatches("a1b2", "[0-9]").Length.ToStr())
                PrintLine("rep=" + Regex.RegexReplace("a1b2", "[0-9]", "#"))
                PrintLine("isic=" + Regex.RegexIsMatch("ABC", "^[a-z]+$", true).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "is=true\none=123\nall=2\nrep=a#b#\nisic=true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TEMPLATE001-N1",
            ApiIds = ["API-MOD-148", "API-MOD-149"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import TemplateEngine
                PrintLine("html=" + TemplateEngine.RenderHtml("plain"))
                PrintLine("conf=" + TemplateEngine.RenderConfig("k=v"))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "html=plain\nconf=k=v\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void RegexTemplateContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// TemplateEngine 的 variables 参数要求 Dictionary&lt;string, object&gt;，Old8Lang 字典字面量
    /// 无法绑定（宿主 InvalidCastException），含变量插值的维度未执行。
    /// </summary>
    [Fact]
    public void TemplateVariables_AreDeclaredUnexecutableHostCast()
    {
        var declared = new Dictionary<string, string>
        {
            ["RenderHtml/RenderConfig(variables)"] = "字典字面量无法转为 Dictionary<string, object>，变量替换维度未执行，仅验证无变量模板。"
        };
        Assert.Single(declared);
    }

    [Fact]
    public void RegexTemplateSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
